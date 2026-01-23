using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

#nullable enable

/// <summary>
/// Minimal narrative grader:
/// - Checks required fields exist
/// - Checks they match the scenario (basic string/keyword matching)
/// - Returns a simple score + feedback
///
/// Design notes:
/// - This is intentionally heuristic-based (string matching), not "true NLP."
/// - Scoring is per-field with partial credit where it makes sense.
/// - The main goal is training feedback, not perfect medical documentation validation.
/// </summary>
public sealed class NarrativeGrader
{
    // -------------------------
    // Regex helpers
    // -------------------------

    // Matches "HH:mm" OR military "HHmm" (e.g., 0945). This is intentionally permissive.
    private static readonly Regex AnyTimeRegex =
        new Regex(@"\b([01]?\d|2[0-3]):[0-5]\d\b|\b([01]?\d|2[0-3])[0-5]\d\b", RegexOptions.Compiled);

    // Matches "27 year" / "27 yr" / "27 y/o" / "27 yo"
    private static readonly Regex AgeRegex =
        new Regex(@"\b(?<age>\d{1,3})\s*(?:year|yr|y/o|yo)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // -------------------------
    // Public API
    // -------------------------

    public NarrativeGradingResult Grade(string narrative, ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        narrative ??= string.Empty;
        string text = Normalize(narrative);

        var checks = new List<FieldCheck>
        {
            // 1) Age (derived from DOB)
            CheckAge(text, scenario),

            // 2) Mechanism of injury
            CheckContains(text, "Mechanism of injury", FormatMOI(scenario.mechanism),
                new[] { FormatMOI(scenario.mechanism) }),

            // 3) Injuries (minimal: keyword matching against InjuryName)
            CheckInjuries(text, scenario),

            // 4) Medic name
            CheckContains(text, "Medic name",
                scenario.callIdentity?.medic_name ?? string.Empty,
                NameTokenize(scenario.callIdentity?.medic_name)),

            // 5) Agency (accept agency name + presence of "ems")
            CheckContains(text, "Agency",
                (scenario.sendingFacility?.ems_agency ?? string.Empty) + " ems",
                new[] { scenario.sendingFacility?.ems_agency ?? string.Empty, "ems" }),

            // 6) From (scene location or sending facility)
            // NOTE: Your previous code used the same value in both branches.
            CheckContains(text, "From",
                GetExpectedFrom(scenario),
                new[] { GetExpectedFrom(scenario) }),

            // 7) Destination
            CheckContains(text, "Destination",
                scenario.receivingFacility?.name ?? string.Empty,
                new[] { scenario.receivingFacility?.name ?? string.Empty }),

            // 8) Time
            CheckTime(text, scenario.arrivalTime),

            // 9) Vitals
            CheckVitals(text)
        };

        return BuildResult(checks);
    }

    public NarrativeGradingResult GradeInterfacility(string narrative, ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        narrative ??= string.Empty;
        string text = Normalize(narrative);

        var checks = new List<FieldCheck>
        {
            // 1) Age
            CheckAge(text, scenario),

            // 2) Calling facility (sending facility)
            CheckContains(text, "Calling facility",
                scenario.sendingFacility?.name ?? string.Empty,
                new[] { scenario.sendingFacility?.name ?? string.Empty }),

            // 3) Arrival time
            CheckTime(text, scenario.arrivalTime),

            // 4) Sending doctor
            CheckContains(text, "Sending doctor",
                scenario.callIdentity?.doctor_name ?? string.Empty,
                NameTokenize(scenario.callIdentity?.doctor_name)),

            // 5) Injuries
            CheckInjuries(text, scenario),

            // 6) MOI
            CheckContains(text, "Mechanism of injury",
                FormatMOI(scenario.mechanism),
                new[] { FormatMOI(scenario.mechanism) }),

            // 7) Receiving facility
            CheckContains(text, "Receiving facility",
                scenario.receivingFacility?.name ?? string.Empty,
                new[] { scenario.receivingFacility?.name ?? string.Empty }),

            // 8) Vitals
            CheckVitals(text)
        };

        return BuildResult(checks);
    }

    // -------------------------
    // Field checks
    // -------------------------

    private static FieldCheck CheckAge(string normalizedText, ScenarioParams scenario)
    {
        int expectedAge = ComputeAgeYears(scenario.dateOfBirth, DateTime.Today);

        var match = AgeRegex.Match(normalizedText);
        if (!match.Success)
            return FieldCheck.Missing("Age", 2, $"Missing age. Expected ~{expectedAge} y/o.");

        if (!int.TryParse(match.Groups["age"].Value, out int statedAge))
            return FieldCheck.Incorrect("Age", 2, $"Could not parse age. Expected ~{expectedAge} y/o.");

        // Allow +/- 1 year rounding.
        if (Math.Abs(statedAge - expectedAge) <= 1)
            return FieldCheck.Correct("Age", 2);

        return FieldCheck.Incorrect("Age", 2, $"Incorrect age. You wrote {statedAge}; expected ~{expectedAge}.");
    }

    private static FieldCheck CheckInjuries(string normalizedText, ScenarioParams scenario)
    {
        // Minimal heuristic:
        // - Tokenize InjuryName and require at least 1-3 meaningful token hits.
        // - This is intentionally forgiving because trainees may paraphrase.
        string injuryName = scenario.injury != null ? scenario.injury.InjuryName : string.Empty;
        string criteria = Normalize(injuryName);

        var tokens = criteria
            .Split(new[] { ' ', ',', '.', ';', ':', '/', '-', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 5) // avoid tiny words that match too easily
            .Distinct()
            .Take(6)
            .ToList();

        if (tokens.Count == 0)
        {
            // Fallback: require generic injury language.
            bool hasAny = normalizedText.Contains("injur") ||
                          normalizedText.Contains("fracture") ||
                          normalizedText.Contains("bleed");

            return hasAny
                ? FieldCheck.Partial("Injuries", 2, "Injuries present (minimal check).")
                : FieldCheck.Missing("Injuries", 2, "Missing injuries description.");
        }

        int hits = tokens.Count(normalizedText.Contains);

        if (hits >= 3) return FieldCheck.Correct("Injuries", 2);
        if (hits >= 1) return FieldCheck.Partial("Injuries", 2, "Some injury info present but incomplete/vague.");
        return FieldCheck.Missing("Injuries", 2, "Missing injuries or too vague.");
    }

    private static FieldCheck CheckTime(string normalizedText, DateTime expectedTime)
    {
        // Current design is permissive:
        // - full credit only if expected HH:mm appears
        // - partial credit if any time exists but doesn't match
        var match = AnyTimeRegex.Match(normalizedText);
        if (!match.Success)
            return FieldCheck.Missing("Time", 2, $"Missing time. Expected around {expectedTime:HH:mm}.");

        string expected = expectedTime.ToString("HH:mm");
        if (normalizedText.Contains(Normalize(expected)))
            return FieldCheck.Correct("Time", 2);

        return FieldCheck.Partial("Time", 2, $"Time present, but expected around {expectedTime:HH:mm}.");
    }

    private static FieldCheck CheckVitals(string normalizedText)
    {
        // Minimal: accept "stable vitals" OR presence of common vitals tokens.
        bool stable = normalizedText.Contains("stable vital") || normalizedText.Contains("vitals stable");
        bool hasTokens = normalizedText.Contains("bp") ||
                         normalizedText.Contains("hr") ||
                         normalizedText.Contains("rr") ||
                         normalizedText.Contains("spo2");

        if (stable || hasTokens)
            return FieldCheck.Correct("Vital signs", 2);

        return FieldCheck.Missing("Vital signs", 2, "Missing vital signs.");
    }

    private static FieldCheck CheckContains(
        string normalizedText,
        string fieldName,
        string expected,
        IEnumerable<string> acceptableTokens)
    {
        var tokens = acceptableTokens
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(Normalize)
            .Distinct()
            .ToList();

        if (tokens.Count == 0)
            return FieldCheck.Partial(fieldName, 2, "No tokens defined to check.");

        bool anyMatch = tokens.Any(normalizedText.Contains);
        if (!anyMatch)
            return FieldCheck.Missing(fieldName, 2, $"Missing or incorrect. Expected: {expected}");

        // Full credit if the full expected string appears.
        string expectedNorm = Normalize(expected);
        if (!string.IsNullOrWhiteSpace(expectedNorm) && normalizedText.Contains(expectedNorm))
            return FieldCheck.Correct(fieldName, 2);

        return FieldCheck.Partial(fieldName, 2, $"Present, but not an exact match. Expected: {expected}");
    }

    // -------------------------
    // Helpers
    // -------------------------

    private static NarrativeGradingResult BuildResult(List<FieldCheck> checks)
    {
        int totalPossible = checks.Sum(c => c.MaxPoints);
        int earned = checks.Sum(c => c.Points);

        return new NarrativeGradingResult
        {
            Score = earned,
            MaxScore = totalPossible,
            FieldChecks = checks,
            Summary = BuildSummary(earned, totalPossible, checks)
        };
    }

    private static int ComputeAgeYears(DateTime dob, DateTime today)
    {
        int age = today.Year - dob.Year;
        if (dob.Date > today.AddYears(-age)) age--;
        return Math.Clamp(age, 0, 120);
    }

    private static string Normalize(string? s)
    {
        s ??= string.Empty;
        s = s.Trim().ToLowerInvariant();
        s = Regex.Replace(s, @"\s+", " ");
        return s;
    }

    private static IEnumerable<string> NameTokenize(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return Array.Empty<string>();

        // Allow partial matches: first name OR last name OR full name.
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1) return new[] { parts[0] };

        return new[] { parts[0], parts[^1], fullName };
    }

    private static string GetExpectedFrom(ScenarioParams scenario)
    {
        // You currently use sendingFacility either way.
        // If you later add a scene location field, swap this.
        return scenario.sendingFacility?.name ?? string.Empty;
    }

    private static string BuildSummary(int earned, int max, List<FieldCheck> checks)
    {
        if (checks == null || checks.Count == 0)
            return $"Score: {earned}/{max}.";

        var missing = checks
            .Where(c => c.Points == 0)
            .Select(c => c.Field)
            .ToList();

        var partial = checks
            .Where(c => c.Points > 0 && c.Points < c.MaxPoints)
            .Select(c => c.Field)
            .ToList();

        if (missing.Count == 0 && partial.Count == 0)
            return $"Perfect score: {earned}/{max}. All required information correctly documented.";

        var parts = new List<string> { $"Score: {earned}/{max}." };

        if (missing.Count > 0)
            parts.Add("Missing: " + string.Join(", ", missing) + ".");

        if (partial.Count > 0)
            parts.Add("Needs improvement: " + string.Join(", ", partial) + ".");

        return string.Join(" ", parts);
    }

    // Replace with your actual MOI formatter / enum mapping
    public static string FormatMOI(Mechanism moi)
    {
        return moi switch
        {
            Mechanism.Ground_Level_Fall => "ground level fall",
            Mechanism.Assault => "assault",
            Mechanism.Motor_Vehicle_Collision => "motor vehicle collision",
            _ => moi.ToString().ToLowerInvariant()
        };
    }
}

// -------------------------
// Result types
// -------------------------

[Serializable]
public class NarrativeGradingResult
{
    public int Score;
    public int MaxScore;
    public string Summary = "";
    public List<FieldCheck> FieldChecks = new List<FieldCheck>();
}

[Serializable]
public class FieldCheck
{
    public string Field = "";
    public int Points;
    public int MaxPoints;
    public string Feedback = "";

    public static FieldCheck Correct(string field, int max) =>
        new FieldCheck { Field = field, Points = max, MaxPoints = max, Feedback = "Correct." };

    public static FieldCheck Partial(string field, int max, string feedback) =>
        new FieldCheck { Field = field, Points = 1, MaxPoints = max, Feedback = feedback };

    public static FieldCheck Missing(string field, int max, string feedback) =>
        new FieldCheck { Field = field, Points = 0, MaxPoints = max, Feedback = feedback };

    public static FieldCheck Incorrect(string field, int max, string feedback) =>
        new FieldCheck { Field = field, Points = 0, MaxPoints = max, Feedback = feedback };
}
