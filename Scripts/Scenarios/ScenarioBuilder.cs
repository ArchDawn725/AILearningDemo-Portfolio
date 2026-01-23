using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Random = UnityEngine.Random;

#nullable enable

public static class ScenarioBuilder
{
    /// <summary>
    /// Produces a stable, LLM-friendly scenario "fact sheet".
    /// 
    /// Design goals:
    /// - Consistent labels (so prompts stay stable)
    /// - Explicit "HIDDEN_FOR_QUIZ" sentinel for any withheld fields
    /// - No prose; only structured facts (easier for LLM + easier to debug)
    /// </summary>
    public static string GetLLMScenarioString(ScenarioParams scenario, bool interfacility, Difficulty difficulty)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        const string Hidden = "HIDDEN_FOR_QUIZ";

        // Stable labels
        string mode = interfacility ? "INTERFACILITY" : "SCENE";
        string diff = difficulty.ToString().ToUpperInvariant();

        // What to reveal/hide
        bool hidePriority = difficulty != Difficulty.Easy;
        bool hideAgeDob = interfacility && difficulty == Difficulty.Hard;

        // Destination hiding rules:
        // - Interfacility: destination should usually be discovered/selected
        // - Hard: destination should be hidden (per your intent)
        bool hideDestination = interfacility || difficulty == Difficulty.Hard;

        // Call type vs arrival mode are different concepts. Keep them separate.
        string callType = interfacility ? "INTERFACILITY_TRANSFER" : "SCENE_CALL";

        // If interfacility, you used callBool previously as "ambulance vs POV" (not ideal naming).
        string arrivalMode = interfacility
            ? (scenario.arrivedByAmbulance ? "AMBULANCE" : "PERSONAL_VEHICLE")
            : "N/A";

        // Caller identity
        // Scene calls: caller is Medic
        // Interfacility calls: caller is Doctor (or Nurse in transfer center mode)
        string callerRole = interfacility ? "DOCTOR" : "MEDIC";
        string callerName = interfacility
            ? scenario.callIdentity.doctor_name
            : scenario.callIdentity.medic_name;

        // Facilities
        // Scene: origin is EMS agency + city
        // Interfacility: origin is sending facility + city
        string originFacility = interfacility
            ? $"{scenario.sendingFacility?.name ?? "UNKNOWN_FACILITY"} in {scenario.sendingFacility?.city ?? "UNKNOWN_CITY"}"
            : $"{scenario.sendingFacility?.ems_agency ?? "UNKNOWN_AGENCY"} EMS picked up from {scenario.sendingFacility?.city ?? "UNKNOWN_CITY"}";

        string destinationFacility = hideDestination
            ? Hidden
            : (scenario.receivingFacility?.name ?? "UNKNOWN_DESTINATION");

        string priority = hidePriority ? Hidden : $"P{scenario.priority}";

        // Age/DOB
        string age = hideAgeDob ? Hidden : scenario.age.ToString();
        string dob = hideAgeDob ? Hidden : scenario.dateOfBirth.ToString("yyyy-MM-dd");

        var sb = new StringBuilder(512);

        sb.AppendLine("SCENARIO:");
        sb.AppendLine($"MODE: {mode}");
        sb.AppendLine($"DIFFICULTY: {diff}");
        sb.AppendLine();

        sb.AppendLine("PATIENT:");
        sb.AppendLine($"AGE: {age}");
        sb.AppendLine($"DOB: {dob}");
        sb.AppendLine($"SEX: {scenario.sex}");
        sb.AppendLine($"NAME: {scenario.callIdentity?.patient_name ?? "UNKNOWN_PATIENT"}");
        sb.AppendLine();

        sb.AppendLine("CLINICAL:");
        sb.AppendLine($"PRIORITY: {priority}");
        sb.AppendLine($"MECHANISM: {NarrativeGrader.FormatMOI(scenario.mechanism)}");
        sb.AppendLine($"INJURY: {scenario.injury?.InjuryName ?? "UNKNOWN_INJURY"}");
        sb.AppendLine($"VITALS: {FormatVitals(scenario.vitals)}");
        sb.AppendLine();

        sb.AppendLine("LOGISTICS:");
        sb.AppendLine($"ORIGIN_FACILITY: {originFacility}");
        sb.AppendLine($"DESTINATION_FACILITY: {destinationFacility}");
        sb.AppendLine($"TIME: {scenario.arrivalTime:HH:mm}");
        sb.AppendLine($"CALL_TYPE: {callType}");
        sb.AppendLine($"ARRIVAL_MODE: {arrivalMode}");
        sb.AppendLine();

        sb.AppendLine("CONTACT:");
        sb.AppendLine($"CALLER_ROLE: {callerRole}");
        sb.AppendLine($"CALLER_NAME: {callerName}");
        sb.AppendLine($"CALLBACK: {scenario.callIdentity?.callback_number ?? "UNKNOWN_CALLBACK"}");

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Transfer center phase uses a "header only" context: identity without clinical details.
    /// This prevents leaking scenario answers while still allowing realistic back-and-forth.
    /// </summary>
    public static string GetTransferCenterHeaderOnly(ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        var sb = new StringBuilder(256);

        sb.AppendLine("TRANSFER_CENTER_CONTEXT (NO CLINICAL DETAILS PROVIDED):");
        sb.AppendLine("CALLER_ROLE: Nurse");

        // If you later add nurse_name to CallIdentity, switch to that.
        sb.AppendLine($"CALLER_NAME: {scenario.callIdentity?.doctor_name ?? "UNKNOWN_CALLER"}");

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Creates a randomized scenario with:
    /// - Injury + specialty derived from your injury pool
    /// - Priority derived from injury (then modified by comorbidity)
    /// - Mechanism, demographics, and vitals generated based on difficulty
    /// 
    /// NOTE:
    /// sendingFacility/receivingFacility are left null here.
    /// Your RagContentProvider fills those in later.
    /// </summary>
    public static ScenarioParams CreateScenario(
        List<InjurySO> injurySOs,
        Difficulty difficulty,
        CallIdentity? callIdentity,
        QuizType quizType = QuizType.None)
    {
        if (injurySOs == null || injurySOs.Count == 0)
            throw new ArgumentException("injurySOs is null or empty.", nameof(injurySOs));

        // 1) Pick injury (weighted selection based on weaknesses + difficulty)
        InjurySO injury = WeightedVariableSelector.SelectInjury(injurySOs, difficulty, quizType)
            ?? throw new InvalidOperationException("SelectInjury returned null (injury pool may be empty after filtering).");

        // 2) Priority derived from injury (1 is highest acuity)
        int priority = injury.Priority;

        // 3) Comorbidity (difficulty influences chance)
        Comorbidity comorbidity = Comorbidity.None;

        // 4) Mechanism of injury
        Mechanism mechanism = EnumUtils.GetRandomEnumValue<Mechanism>();

        // 5) Specialty derived from injury
        Specialty specialty = injury.Specialty;

        // 6) Other random params
        int comorbidityChance = (int)difficulty * 10; // Easy=0, Medium=10, Hard=20
        if (priority != 1 && Random.Range(0, 100) < comorbidityChance)
            comorbidity = EnumUtils.GetRandomEnumValue<Comorbidity>(minValue: 1); // skip None

        // No pediatrics unless Hard
        if (difficulty != Difficulty.Hard && comorbidity == Comorbidity.Is_Infant)
            comorbidity = Comorbidity.None;

        int age = GenerateAge(difficulty, comorbidity);

        // If comorbidity increases complexity, optionally bump acuity (never below 1)
        if (comorbidity != Comorbidity.None)
            priority = Mathf.Clamp(priority - 1, 1, 3);

        Sex sex = Random.value < 0.49f ? Sex.Male : Sex.Female;

        Vitals vitals = GenerateVitals(comorbidity, specialty);

        bool arrivedByAmbulance = Random.value < 0.5f;
        DateTime arrivalTime = DateTime.Now.AddMinutes(-Random.Range(5, 120));

        int daysOffset = Random.Range(0, 365);
        DateTime dob = DateTime.Now.AddYears(-age).AddDays(-daysOffset);

        return new ScenarioParams
        {
            age = age,
            sex = sex,

            priority = priority,
            comorbidity = comorbidity,

            specialty = specialty,
            mechanism = mechanism,

            injury = injury,
            vitals = vitals,

            sendingFacility = null,
            receivingFacility = null,

            callIdentity = callIdentity,
            arrivedByAmbulance = arrivedByAmbulance,
            arrivalTime = arrivalTime,
            dateOfBirth = dob,
        };
    }

    private static int GenerateAge(Difficulty difficulty, Comorbidity comorbidity)
    {
        // Hard allows pediatrics; otherwise keep adults by default.
        int age = difficulty == Difficulty.Hard
            ? Random.Range(5, 56)
            : Random.Range(18, 56);

        if (comorbidity == Comorbidity.Is_Geriatric)
            age = Random.Range(56, 115);

        if (comorbidity == Comorbidity.Is_Infant)
            age = Random.Range(0, 6);

        return age;
    }

    private static Vitals GenerateVitals(Comorbidity comorbidity, Specialty specialty)
    {
        Vitals vitals;

        if (comorbidity == Comorbidity.Has_Unstable_vitals)
        {
            vitals.hr = Random.Range(100, 150);
            vitals.rr = Random.Range(29, 40);
            vitals.sbp = Random.Range(70, 90);
            vitals.dbp = Random.Range(40, 80);
            vitals.spo2 = Random.Range(80, 100);
            vitals.o2 = Random.Range(0, 16);
        }
        else
        {
            vitals.hr = Random.Range(60, 101);   // 60–100
            vitals.rr = Random.Range(10, 30);    // 10–29
            vitals.sbp = Random.Range(90, 181);  // 90–180
            vitals.dbp = Random.Range(50, 121);  // 50–120
            vitals.spo2 = Random.Range(95, 101); // 95–100
            vitals.o2 = Random.Range(0, 3);      // 0–2
        }

        // GCS: neurosurgery scenarios get lower GCS range.
        vitals.gcs = specialty == Specialty.neurosurgery
            ? Random.Range(10, 16)
            : Random.Range(14, 16);

        // Safety clamp: DBP cannot be >= SBP
        if (vitals.dbp >= vitals.sbp)
            vitals.dbp = Math.Max(0, vitals.sbp - 10);

        return vitals;
    }

    private static string FormatVitals(Vitals v)
    {
        // Keep formatting stable; avoid "null" or missing fields.
        return $"HR={v.hr} | RR={v.rr} | BP={v.sbp}/{v.dbp} | SpO2={v.spo2}% on {v.o2}L | GCS={v.gcs}";
    }
}

public enum Sex { Male, Female }

public enum Comorbidity
{
    None,
    Is_Geriatric,
    Is_Infant,
    Has_Unstable_vitals
}

public enum Mechanism
{
    Ground_Level_Fall,
    Motor_Vehicle_Collision,
    Assault
}

[Serializable]
public class ScenarioParams
{
    public int age;
    public Sex sex;

    public int priority; // injury-derived, then modified by comorbidity (clamped 1..3)
    public Comorbidity comorbidity;

    public Specialty specialty;
    public Mechanism mechanism;

    public InjurySO injury;

    public Vitals vitals;

    public HospitalRecord sendingFacility;

    // Fixed spelling: receiving (was recieving)
    public HospitalRecord receivingFacility;

    public CallIdentity callIdentity;

    // Fixed naming: describes what it actually means (was callBoolen)
    public bool arrivedByAmbulance;

    public DateTime arrivalTime;

    // Fixed naming: consistent PascalCase for acronym (was date_of_birth)
    public DateTime dateOfBirth;
}

[Serializable]
public struct Vitals
{
    public int hr;
    public int rr;
    public int sbp;
    public int dbp;
    public int spo2;
    public int o2;
    public int gcs;
}

public static class EnumUtils
{
    /// <summary>
    /// Returns a random value from the given enum type.
    /// 
    /// minValue lets you skip early enum values (commonly used to skip "None").
    /// </summary>
    public static T GetRandomEnumValue<T>(int minValue = 0) where T : Enum
    {
        Array values = Enum.GetValues(typeof(T));
        int randomIndex = UnityEngine.Random.Range(minValue, values.Length);
        return (T)values.GetValue(randomIndex);
    }
}
