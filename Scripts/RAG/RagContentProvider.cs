using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Random = UnityEngine.Random;

#nullable enable

/// <summary>
/// Provides RAG-backed content and scenario inputs:
/// - Downloads and caches hospital list from local API
/// - Provides hospital filtering + capability matching
/// - Generates scenarios (mock + interfacility) with facilities chosen from the cached data
///
/// Notes:
/// - This class intentionally does not own "grading" or "quiz state".
/// - Initialization is lazy (first call triggers API download).
/// - Initialization is concurrency-safe: multiple callers will await the same in-flight task.
/// </summary>
public sealed class RagContentProvider : MonoBehaviour
{
    private const string HospitalListUrl = "http://127.0.0.1:8000/hospitals/list";
    private const int RequestTimeoutSeconds = 5;

    [Header("Content Sources")]
    [SerializeField] private List<HospitalRecord> _allHospitals = new();
    [SerializeField] private List<HospitalRecord> _allLowLevelHospitals = new(); // used for sending facilities

    [Header("Injury Pool")]
    [SerializeField] private List<InjurySO> _injuries = new();

    private bool _initialized;
    private Task? _initializeTask;

    private LLMService? _llm;

    private async Task EnsureInitializedAsync()
    {
        if (_initialized) return;

        // Concurrency-safe: if multiple callers enter, they share one in-flight init task.
        _initializeTask ??= InitializeAsync();
        await _initializeTask;
    }

    private async Task InitializeAsync()
    {
        _allHospitals = await GetAllHospitalsAsync();
        _allLowLevelHospitals = FilterEligibleTraumaHospitals(_allHospitals);

        _llm = GetComponent<LLMService>();
        if (_llm == null)
            Debug.LogWarning($"[{nameof(RagContentProvider)}] No {nameof(LLMService)} found on '{name}'. Mock scenarios will fail.", this);

        _initialized = true;
    }

    /// <summary>
    /// Returns a random injury from the configured injury pool that is allowed at the given difficulty.
    /// </summary>
    public InjurySO? GetRandomInjury(Difficulty difficulty)
    {
        if (_injuries == null || _injuries.Count == 0)
            return null;

        var possible = new List<InjurySO>();
        foreach (InjurySO inj in _injuries)
        {
            if (inj == null) continue;

            // If your InjurySO was renamed to InjurySO.Difficulty (PascalCase), update here.
            if ((int)inj.Difficulty <= (int)difficulty)
                possible.Add(inj);
        }

        if (possible.Count == 0)
            return null;

        return possible[Random.Range(0, possible.Count)];
    }

    public ScenarioParams GenerateBlankScenario(Difficulty difficulty, QuizType type)
    {
        // ScenarioBuilder handles injury selection; this method intentionally stays synchronous.
        return ScenarioBuilder.CreateScenario(_injuries, difficulty, null, type);
    }

    public async Task<ScenarioParams> GenerateInterfacilityScenario(Difficulty difficulty, QuizType quizType)
    {
        await EnsureInitializedAsync();

        ScenarioParams scenario = ScenarioBuilder.CreateScenario(_injuries, difficulty, null, quizType);

        scenario.sendingFacility = WeightedVariableSelector.SelectSendingFacility(_allLowLevelHospitals);

        // Build destination pool by specialty capability, then choose closest.
        List<HospitalRecord> pool = HospitalsWithCapability(scenario.specialty);
        scenario.receivingFacility = FindClosestHospital(scenario.sendingFacility, pool);

        return scenario;
    }

    public async Task<ScenarioParams> GenerateMockScenario(Difficulty difficulty, QuizType quizType = QuizType.None)
    {
        await EnsureInitializedAsync();

        if (_llm == null)
            throw new InvalidOperationException($"{nameof(LLMService)} component is missing; cannot generate call identity.");

        CallIdentity identity = await _llm.GenerateCallIdentityAsync();

        ScenarioParams scenario = ScenarioBuilder.CreateScenario(_injuries, difficulty, identity, quizType);

        scenario.sendingFacility = WeightedVariableSelector.SelectSendingFacility(_allLowLevelHospitals);

        List<HospitalRecord> pool = HospitalsWithCapability(scenario.specialty);
        scenario.receivingFacility = FindClosestHospital(scenario.sendingFacility, pool);

        return scenario;
    }

    // -------------------------
    // Web requests
    // -------------------------

    private static async Task<string> WebRequestAsync(string url)
    {
        using var req = UnityWebRequest.Get(url);
        req.timeout = RequestTimeoutSeconds;

        var op = req.SendWebRequest();
        while (!op.isDone)
            await Task.Yield();

        bool ok = req.result == UnityWebRequest.Result.Success;

        if (!ok)
        {
            string body = req.downloadHandler?.text ?? string.Empty;
            string bodyPreview = body.Length > 300 ? body.Substring(0, 300) : body;

            Debug.LogError(
                $"[{nameof(RagContentProvider)}] Request failed\n" +
                $"- URL: {url}\n" +
                $"- Result: {req.result}\n" +
                $"- Code: {req.responseCode}\n" +
                $"- Error: {req.error}\n" +
                $"- Body (first 300): {bodyPreview}"
            );

            return string.Empty;
        }

        string text = req.downloadHandler?.text ?? string.Empty;

        if (string.IsNullOrWhiteSpace(text))
            Debug.LogWarning($"[{nameof(RagContentProvider)}] Request succeeded but body was empty. URL: {url} Code: {req.responseCode}");

        return text;
    }

    private static async Task<List<HospitalRecord>> GetAllHospitalsAsync()
    {
        string responseJson = await WebRequestAsync(HospitalListUrl);

        if (string.IsNullOrWhiteSpace(responseJson))
        {
            Debug.LogError($"[{nameof(RagContentProvider)}] Empty response from {HospitalListUrl}");
            return new List<HospitalRecord>();
        }

        // Useful when the endpoint returns HTML stack traces or error pages.
        string preview = responseJson.Length > 300 ? responseJson.Substring(0, 300) : responseJson;
        Debug.Log($"[{nameof(RagContentProvider)}] Hospital list raw response (first 300 chars): {preview}");

        var parsed = JsonUtility.FromJson<HospitalListResponse>(responseJson);

        if (parsed == null)
        {
            Debug.LogError($"[{nameof(RagContentProvider)}] JsonUtility returned null. JSON did not match expected shape.");
            return new List<HospitalRecord>();
        }

        if (parsed.hospitals == null)
        {
            Debug.LogError($"[{nameof(RagContentProvider)}] parsed.hospitals is null. Expected JSON like {{ \"hospitals\": [...] }}");
            return new List<HospitalRecord>();
        }

        return parsed.hospitals.Where(h => h != null).ToList();
    }

    // -------------------------
    // Hospital selection helpers
    // -------------------------

    private static List<HospitalRecord> FilterEligibleTraumaHospitals(List<HospitalRecord> hospitals)
    {
        // For sending facilities we want either "no trauma level" (-1) or lower levels (3/4),
        // because these are the ones that would call in to transfer out.
        return hospitals
            .Where(h =>
                h != null &&
                (h.trauma_level == -1 ||
                 h.trauma_level == 3 ||
                 h.trauma_level == 4))
            .ToList();
    }

    /// <summary>
    /// Returns hospitals that list the requested specialty capability.
    ///
    /// IMPORTANT:
    /// This assumes HospitalRecord.capabilities contains tokens that match Specialty enum names.
    /// Example: "hand_surgery" or "HAND_SURGERY" depending on your backend.
    ///
    /// If your backend stores "HAND" while the enum is "hand_surgery", you must map between them.
    /// </summary>
    public List<HospitalRecord> HospitalsWithCapability(Specialty specialty)
    {
        var results = new List<HospitalRecord>();

        if (_allHospitals == null || _allHospitals.Count == 0)
            return results;

        // Use enum token; compare case-insensitively.
        string required = specialty.ToString();

        for (int i = 0; i < _allHospitals.Count; i++)
        {
            HospitalRecord h = _allHospitals[i];
            if (h == null || h.capabilities == null) continue;

            for (int c = 0; c < h.capabilities.Length; c++)
            {
                if (string.Equals(h.capabilities[c], required, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(h);
                    break;
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Finds the closest hospital from a set of candidates using the Haversine distance.
    /// </summary>
    public static HospitalRecord? FindClosestHospital(
        HospitalRecord start,
        List<HospitalRecord> candidates,
        bool allowSameHospital = false)
    {
        if (start == null) throw new ArgumentNullException(nameof(start));
        if (start.location == null) throw new ArgumentException("start.location is null", nameof(start));
        if (candidates == null || candidates.Count == 0) return null;

        // If start coordinates are missing, distance calculations are meaningless.
        if (IsUnset(start.location.lat, start.location.lon))
            return null;

        double bestKm = double.MaxValue;
        HospitalRecord? best = null;

        for (int i = 0; i < candidates.Count; i++)
        {
            HospitalRecord h = candidates[i];
            if (h == null || h.location == null) continue;

            if (!allowSameHospital && h.hospital_id == start.hospital_id)
                continue;

            if (IsUnset(h.location.lat, h.location.lon))
                continue;

            double km = HaversineKm(start.location.lat, start.location.lon, h.location.lat, h.location.lon);
            if (km < bestKm)
            {
                bestKm = km;
                best = h;
            }
        }

        return best;
    }

    private static bool IsUnset(double lat, double lon)
        => Math.Abs(lat) < 0.000001 && Math.Abs(lon) < 0.000001;

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0; // Earth radius in km
        double dLat = ToRad(lat2 - lat1);
        double dLon = ToRad(lon2 - lon1);

        double a =
            Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
            Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) *
            Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

        double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return R * c;
    }

    private static double ToRad(double deg) => deg * (Math.PI / 180.0);
}

[Serializable]
public class HospitalRecord
{
    public string hospital_id = "";
    public string name = "";

    public int trauma_level; // expect -1 if None, or 1–4

    public Location location = new Location();
    public TraumaRotation trauma_rotation = new TraumaRotation();

    public string[] capabilities = Array.Empty<string>();

    public int region;
    public string state = "";
    public string city = "";
    public string ems_agency = "";
}

[Serializable]
public class TraumaRotation
{
    public string group = ""; // "okc_hand", "tulsa_p1", ...
    public string rule = "";  // "scheduled", "even_days", "odd_days"
}

[Serializable]
public class Location
{
    public double lat;
    public double lon;
}

[Serializable]
public class HospitalListResponse
{
    public List<HospitalRecord> hospitals = new();
}

/// <summary>
/// Specialty capability tokens used for hospital matching.
/// NOTE: These must match whatever your backend stores in HospitalRecord.capabilities.
/// </summary>
public enum Specialty
{
    er_24_7,
    facial_trauma,
    general_surgery,
    hand_surgery,
    neurosurgery,
    burn,
    orthopedics,
    trauma_surgery,
    cardiothoracic,
    vascular,
    acetabular_surgery,
    plastic_surgery,
    bariatric,
    obstetrics,
    ophthalmology,
    pediatric
}
