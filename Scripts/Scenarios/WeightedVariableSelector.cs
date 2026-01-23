using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

#nullable enable

/// <summary>
/// Selects values using weighted randomness based on trainee "weakness" data from saved quiz attempts.
///
/// Core idea:
/// - Each category (Specialty / Priority / Region) has a "wrong count" score, seeded with a default value.
/// - Wrong counts are converted into weights, then picked via roulette selection.
/// - For injury selection, a primary axis is chosen (specialty or priority) depending on quiz type.
/// - A light secondary bias is optionally applied within the chosen primary category.
///
/// Important behavior details:
/// - A new category starts at <see cref="DefaultInitializedWrongCount"/> so it gets selected early/often.
/// - Correct answers reduce wrong count; incorrect answers increase it.
/// - Wrong counts never go below 0.
/// - Weights are clamped between <see cref="BaseWeight"/> and <see cref="MaxWeight"/>.
/// </summary>
public static class WeightedVariableSelector
{
    // Weakness -> weight tuning (used for Specialty + Priority weakness weights)
    // These are static readonly so they cannot be modified at runtime by accident.
    private static readonly int DefaultInitializedWrongCount = 10; // seeded "weakness" for unseen categories
    private static readonly int BaseWeight = 1;
    private static readonly int WrongCountMultiplier = 3;
    private static readonly int MaxWeight = 30;

    // How strongly priority weakness influences injury pick (inside chosen specialty)
    private static readonly int PrioritySecondaryBiasMultiplier = 2;

    /// <summary>
    /// Selects an injury from a pool using weighted bias based on past performance.
    ///
    /// Steps:
    /// 1) Filter injuries by difficulty <= quizDifficulty.
    /// 2) Build "wrong count" maps (seeded with defaults, adjusted by saves).
    /// 3) Convert wrong counts into weights.
    /// 4) Choose either a specialty or priority bucket (based on quizType).
    /// 5) Choose a specific injury within that bucket, applying secondary bias.
    ///
    /// Returns null if input list is null/empty or filtering results in an empty pool.
    /// </summary>
    public static InjurySO? SelectInjury(
        List<InjurySO> injurySOs,
        Difficulty quizDifficulty,
        QuizType quizType = QuizType.None)
    {
        if (injurySOs == null || injurySOs.Count == 0)
            return null;

        // 1) Filter by quiz difficulty + gather allowed keys
        var pool = new List<InjurySO>();
        var allowedSpecialties = new HashSet<Specialty>();
        var allowedPriorities = new HashSet<int>();

        foreach (var inj in injurySOs)
        {
            if (inj == null) continue;
            if ((int)inj.Difficulty > (int)quizDifficulty) continue;

            pool.Add(inj);
            allowedSpecialties.Add(inj.Specialty);
            allowedPriorities.Add(inj.Priority);
        }

        if (pool.Count == 0)
            return null;

        // 2) Weakness maps from saves (safe: empty saves => initialized defaults for allowed keys)
        BuildWeaknessMaps(
            allowedSpecialties,
            allowedPriorities,
            out var specialtyWrongCounts,
            out var priorityWrongCounts);

        // 3) Convert wrongCounts -> weights (category weights)
        var specialtyWeights = BuildWeights(specialtyWrongCounts); // Dictionary<Specialty,int>
        var priorityWeights = BuildWeights(priorityWrongCounts);   // Dictionary<int,int>

        // 4) Branch by quiz type (primary selection axis)
        switch (quizType)
        {
            case QuizType.Specialty:
                return SelectInjuryBySpecialty(pool, specialtyWeights, priorityWrongCounts);

            case QuizType.Priority:
                return SelectInjuryByPriority(pool, priorityWeights, specialtyWrongCounts);

            default:
                return SelectInjuryBalanced(pool, specialtyWeights, priorityWeights);
        }
    }

    /// <summary>
    /// Selects a sending facility by biased region selection.
    /// Regions that trainees historically struggle with are picked more frequently.
    ///
    /// Returns null if hospitals is null/empty.
    /// </summary>
    public static HospitalRecord? SelectSendingFacility(List<HospitalRecord> hospitals)
    {
        if (hospitals == null || hospitals.Count == 0)
            return null;

        // 1) Build allowed regions + region -> hospitals map
        var allowedRegions = new HashSet<int>();
        var regionToHospitals = new Dictionary<int, List<HospitalRecord>>();

        foreach (var h in hospitals)
        {
            if (h == null) continue;

            int region = h.region;
            allowedRegions.Add(region);

            if (!regionToHospitals.TryGetValue(region, out var list))
            {
                list = new List<HospitalRecord>();
                regionToHospitals[region] = list;
            }

            list.Add(h);
        }

        if (allowedRegions.Count == 0)
            return hospitals[Random.Range(0, hospitals.Count)];

        // 2) Build region weakness map from saves (safe if no saves)
        var regionWrongCounts = BuildRegionWrongCountMap(allowedRegions);

        // 3) Convert weakness -> weights
        var regionWeights = BuildWeights(regionWrongCounts);

        if (regionWeights.Count == 0)
            return hospitals[Random.Range(0, hospitals.Count)];

        // 4) Pick region
        int chosenRegion = PickWeighted(regionWeights);

        // 5) Pick hospital from that region
        if (!regionToHospitals.TryGetValue(chosenRegion, out var candidates) || candidates.Count == 0)
            return hospitals[Random.Range(0, hospitals.Count)];

        return candidates[Random.Range(0, candidates.Count)];
    }

    // -------------------------
    // Injury selection helpers
    // -------------------------

    private static InjurySO SelectInjuryBySpecialty(
        List<InjurySO> pool,
        Dictionary<Specialty, int> specialtyWeights,
        Dictionary<int, int> priorityWrongCounts)
    {
        Specialty chosenSpecialty = PickWeighted(specialtyWeights);

        var candidates = new List<InjurySO>();
        foreach (var inj in pool)
            if (inj.Specialty == chosenSpecialty)
                candidates.Add(inj);

        if (candidates.Count == 0)
            return pool[Random.Range(0, pool.Count)];

        // Within the chosen specialty, bias injuries by:
        // - difficulty (harder gets a little extra weight)
        // - the trainee's weakness in the injury's priority (secondary bias)
        var injuryWeights = new Dictionary<InjurySO, int>(candidates.Count);
        foreach (var inj in candidates)
        {
            int difficultyWeight = ((int)inj.Difficulty) + 1; // Easy=1, Medium=2, Hard=3

            priorityWrongCounts.TryGetValue(inj.Priority, out int prWrong);
            int priorityWeight = BaseWeight + (Mathf.Max(0, prWrong) * PrioritySecondaryBiasMultiplier);
            priorityWeight = Mathf.Clamp(priorityWeight, BaseWeight, MaxWeight);

            injuryWeights[inj] = difficultyWeight + priorityWeight;
        }

        return PickWeighted(injuryWeights);
    }

    private static InjurySO SelectInjuryByPriority(
        List<InjurySO> pool,
        Dictionary<int, int> priorityWeights,
        Dictionary<Specialty, int> specialtyWrongCounts)
    {
        int chosenPriority = PickWeighted(priorityWeights);

        var candidates = new List<InjurySO>();
        foreach (var inj in pool)
            if (inj.Priority == chosenPriority)
                candidates.Add(inj);

        if (candidates.Count == 0)
            return pool[Random.Range(0, pool.Count)];

        // Within chosen priority, keep specialty bias light (multiplier = 1).
        var injuryWeights = new Dictionary<InjurySO, int>(candidates.Count);
        foreach (var inj in candidates)
        {
            int difficultyWeight = ((int)inj.Difficulty) + 1;

            specialtyWrongCounts.TryGetValue(inj.Specialty, out int spWrong);
            int specialtyWeight = BaseWeight + Mathf.Max(0, spWrong); // light multiplier = 1
            specialtyWeight = Mathf.Clamp(specialtyWeight, BaseWeight, MaxWeight);

            injuryWeights[inj] = difficultyWeight + specialtyWeight;
        }

        return PickWeighted(injuryWeights);
    }

    private static InjurySO SelectInjuryBalanced(
        List<InjurySO> pool,
        Dictionary<Specialty, int> specialtyWeights,
        Dictionary<int, int> priorityWeights)
    {
        // Near-even blend: compute a weight per injury using BOTH its specialty and priority weights.
        // This avoids needing a "50/50 choose primary" mechanic and stays stable.
        var injuryWeights = new Dictionary<InjurySO, int>(pool.Count);

        foreach (var inj in pool)
        {
            int difficultyWeight = ((int)inj.Difficulty) + 1;

            specialtyWeights.TryGetValue(inj.Specialty, out int specW);
            priorityWeights.TryGetValue(inj.Priority, out int prW);

            if (specW <= 0) specW = BaseWeight;
            if (prW <= 0) prW = BaseWeight;

            injuryWeights[inj] = difficultyWeight + specW + prW;
        }

        return PickWeighted(injuryWeights);
    }

    // -------------------------
    // Build weakness maps in ONE pass
    // -------------------------

    private static void BuildWeaknessMaps(
        HashSet<Specialty> allowedSpecialties,
        HashSet<int> allowedPriorities,
        out Dictionary<Specialty, int> specialtyWrongCounts,
        out Dictionary<int, int> priorityWrongCounts)
    {
        specialtyWrongCounts = new Dictionary<Specialty, int>();
        priorityWrongCounts = new Dictionary<int, int>();

        // Initialize allowed keys to the default wrong count.
        // This intentionally causes "new" categories to show up frequently early on.
        foreach (var s in allowedSpecialties) specialtyWrongCounts[s] = DefaultInitializedWrongCount;
        foreach (var p in allowedPriorities) priorityWrongCounts[p] = DefaultInitializedWrongCount;

        var saves = QuizSaveManager.LoadAllSaves();
        if (saves == null || saves.Count == 0)
            return;

        foreach (var save in saves)
        {
            if (save?.attempts == null) continue;

            foreach (var a in save.attempts)
            {
                if (a?.grading == null) continue;

                bool correct = a.grading.score > 0;

                // Specialty adjustment
                if (specialtyWrongCounts.ContainsKey(a.SpecialtyTested))
                {
                    specialtyWrongCounts[a.SpecialtyTested] += correct ? -1 : 1;
                    if (specialtyWrongCounts[a.SpecialtyTested] < 0)
                        specialtyWrongCounts[a.SpecialtyTested] = 0;
                }

                // Priority adjustment
                if (priorityWrongCounts.ContainsKey(a.PriorityTested))
                {
                    priorityWrongCounts[a.PriorityTested] += correct ? -1 : 1;
                    if (priorityWrongCounts[a.PriorityTested] < 0)
                        priorityWrongCounts[a.PriorityTested] = 0;
                }
            }
        }
    }

    private static Dictionary<int, int> BuildRegionWrongCountMap(HashSet<int> allowedRegions)
    {
        var result = new Dictionary<int, int>();

        // Initialize allowed regions to the default wrong count.
        foreach (int r in allowedRegions)
            result[r] = DefaultInitializedWrongCount;

        var saves = QuizSaveManager.LoadAllSaves();
        if (saves == null || saves.Count == 0)
            return result;

        foreach (var save in saves)
        {
            if (save?.attempts == null) continue;

            foreach (var a in save.attempts)
            {
                if (a?.grading == null) continue;

                int region = a.RegionTested;
                if (!result.ContainsKey(region)) continue;

                bool correct = a.grading.score > 0;

                result[region] += correct ? -1 : 1;
                if (result[region] < 0)
                    result[region] = 0;
            }
        }

        return result;
    }

    // -------------------------
    // Generic weight + weighted pick utilities
    // -------------------------

    private static Dictionary<T, int> BuildWeights<T>(Dictionary<T, int> wrongCounts) where T : notnull
    {
        var weights = new Dictionary<T, int>();
        if (wrongCounts == null || wrongCounts.Count == 0)
            return weights;

        foreach (var kvp in wrongCounts)
        {
            int wrong = Mathf.Max(0, kvp.Value);
            int weight = BaseWeight + (wrong * WrongCountMultiplier);
            weight = Mathf.Clamp(weight, BaseWeight, MaxWeight);
            weights[kvp.Key] = weight;
        }

        return weights;
    }

    /// <summary>
    /// Roulette-wheel selection:
    /// - Sums all weights
    /// - Rolls [0, total)
    /// - Walks through entries subtracting each weight until roll < 0
    /// </summary>
    private static T PickWeighted<T>(Dictionary<T, int> weights) where T : notnull
    {
        if (weights == null || weights.Count == 0)
            throw new ArgumentException("Weights dictionary is null or empty.", nameof(weights));

        int total = 0;
        foreach (var w in weights.Values)
            total += Mathf.Max(0, w);

        // If all weights are <= 0, fall back to uniform random choice of keys.
        if (total <= 0)
        {
            var keys = new List<T>(weights.Keys);
            return keys[Random.Range(0, keys.Count)];
        }

        int roll = Random.Range(0, total);

        foreach (var kvp in weights)
        {
            roll -= Mathf.Max(0, kvp.Value);
            if (roll < 0)
                return kvp.Key;
        }

        // Should be unreachable, but keep a deterministic fallback.
        foreach (var kvp in weights)
            return kvp.Key;

        throw new InvalidOperationException("PickWeighted failed unexpectedly.");
    }
}
