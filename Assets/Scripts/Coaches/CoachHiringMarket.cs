using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CoachHiringMarket : MonoBehaviour
{
    [Header("Team Configuration")]
    [SerializeField] private string teamId = "4d1c8be1-c9f0-4f0f-9e91-b424d8343f86";

    [Header("Coach Slot 1 Elements")]
    public TextMeshProUGUI nameText1;
    public TextMeshProUGUI salaryText1;
    public TextMeshProUGUI ratingText1;
    public TextMeshProUGUI Type1;
    public Button viewCoachButton1;
    public Button compareCoachButton1;
    public Transform specialtiesContainer1;
    public GameObject specialtyPrefab1;

    [Header("Coach Slot 2 Elements")]
    public TextMeshProUGUI nameText2;
    public TextMeshProUGUI salaryText2;
    public TextMeshProUGUI ratingText2;
    public TextMeshProUGUI Type2;
    public Button viewCoachButton2;
    public Button compareCoachButton2;
    public Transform specialtiesContainer2;
    public GameObject specialtyPrefab2;

    [Header("Coach Filtering")]
    public Dropdown filterDropdown;
    public TextMeshProUGUI budgetText;

    [Header("Details Screen")]
    public GameObject coachDetailsScreen;

    [Header("Testing Controls")]
    public TextMeshProUGUI instructionsText;

    private string currentFilter = "ALL";
    private string[] filterTypes = { "ALL", "D", "O", "S" };
    private int currentFilterIndex = 0;

    private CoachDatabaseRecord dbCoach1;
    private CoachDatabaseRecord dbCoach2;
    private bool _hasLoaded;

    private void Start()
    {
        if (instructionsText != null)
            instructionsText.text = "N = New Coaches, F = Filter Type";

        SetupFilterDropdown();
        WireDetailsButtons();
    }

    private void WireDetailsButtons()
    {
        if (viewCoachButton1 != null)
            viewCoachButton1.onClick.AddListener(() => ShowDetails(dbCoach1));
        if (viewCoachButton2 != null)
            viewCoachButton2.onClick.AddListener(() => ShowDetails(dbCoach2));
    }

    private void ShowDetails(CoachDatabaseRecord coach)
    {
        if (coach == null || coachDetailsScreen == null) return;
        var populator = coachDetailsScreen.GetComponentInChildren<CoachProfilePopulator>(true);
        if (populator != null)
            populator.PopulateFromRecord(coach);
        gameObject.SetActive(false);
        coachDetailsScreen.SetActive(true);
    }

    private void OnEnable()
    {
        // Only auto-load the first time — returning from details keeps the same coaches.
        if (!_hasLoaded)
        {
            RefreshCoaches();
            _hasLoaded = true;
        }
        UpdateBudgetDisplay();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.N))
            RefreshCoaches();

        if (Input.GetKeyDown(KeyCode.F))
            CycleFilterType();
    }

    // Loads available coaches from CoachesService, applies current filter, picks 2 random.
    public void RefreshCoaches()
    {
        var available = CoachesService.GetAvailableCoaches(PlayerIdProvider.Get());
        var filtered = FilterCoaches(available, currentFilter);

        if (filtered.Count >= 2)
        {
            var random = GetRandomCoaches(filtered, 2);
            dbCoach1 = random[0];
            dbCoach2 = random[1];
        }
        else if (filtered.Count == 1)
        {
            dbCoach1 = filtered[0];
            dbCoach2 = null;
        }
        else
        {
            dbCoach1 = null;
            dbCoach2 = null;
        }

        UpdateCoachDisplay();
    }

    private void UpdateBudgetDisplay()
    {
        if (budgetText == null) return;
        var wallet = new EconomyService().GetWallet(PlayerIdProvider.Get());
        budgetText.text = wallet != null
            ? $"Budget: {wallet.coins.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} coins | {wallet.gems.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} gems"
            : "Budget: --";
    }

    #region Filter Management

    private void SetupFilterDropdown()
    {
        if (filterDropdown == null) return;
        filterDropdown.ClearOptions();
        filterDropdown.AddOptions(new List<string> { "All", "Defense", "Offense", "Special Teams" });
        filterDropdown.onValueChanged.AddListener(OnFilterChanged);
    }

    public void OnFilterChanged(int index)
    {
        string[] filterMappings = { "ALL", "D", "O", "S" };
        if (index < 0 || index >= filterMappings.Length) return;
        currentFilter = filterMappings[index];
        currentFilterIndex = index;
        RefreshCoaches();
        Debug.Log($"[CoachHiringMarket] Filter changed to: {GetFilterDisplayName(currentFilter)}");
    }

    public void ToggleFilter()
    {
        RefreshCoaches();
    }

    public void CycleFilterType()
    {
        currentFilterIndex = (currentFilterIndex + 1) % filterTypes.Length;
        currentFilter = filterTypes[currentFilterIndex];

        if (filterDropdown != null)
            filterDropdown.value = currentFilterIndex;

        RefreshCoaches();
        Debug.Log($"[CoachHiringMarket] Cycled filter to: {GetFilterDisplayName(currentFilter)}");
    }

    private string GetFilterDisplayName(string filter)
    {
        switch (filter)
        {
            case "ALL": return "All";
            case "D":   return "Defense";
            case "O":   return "Offense";
            case "S":   return "Special Teams";
            default:    return "Unknown";
        }
    }

    #endregion

    #region UI Update Methods

    private void UpdateCoachDisplay()
    {
        UpdateDatabaseCoachDisplay1(dbCoach1);
        UpdateDatabaseCoachDisplay2(dbCoach2);
    }

    private void UpdateDatabaseCoachDisplay1(CoachDatabaseRecord coach)
    {
        if (coach == null)
        {
            if (nameText1 != null)   nameText1.text   = "Name: —";
            if (salaryText1 != null) salaryText1.text = "Salary: —";
            if (ratingText1 != null) ratingText1.text = "Rating: —";
            if (Type1 != null)       Type1.text       = "Type: —";
            if (compareCoachButton1 != null) compareCoachButton1.interactable = false;
            if (specialtiesContainer1 != null)
                foreach (Transform child in specialtiesContainer1) Destroy(child.gameObject);
            return;
        }

        if (nameText1 != null)
            nameText1.text = "Name: " + coach.coach_name;

        if (salaryText1 != null)
        {
            float weeklySalary = (coach.salary * 1000000f) / 52f;
            salaryText1.text = "Salary: " + $"${weeklySalary.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}/wk";
        }

        if (ratingText1 != null)
            ratingText1.text = "Rating: " + $"{CalculateStarRating(coach.overall_rating)} Stars";

        if (Type1 != null)
            Type1.text = "Type: " + GetCoachTypeDisplayName(coach.coach_type);

         if (compareCoachButton1 != null)
            compareCoachButton1.interactable = HasSlottedCoachForRole(coach.coach_type);

        UpdateSpecialtiesDisplay1(coach);
    }

    private void UpdateDatabaseCoachDisplay2(CoachDatabaseRecord coach)
    {
        if (coach == null)
        {
            if (nameText2 != null)   nameText2.text   = "Name: —";
            if (salaryText2 != null) salaryText2.text = "Salary: —";
            if (ratingText2 != null) ratingText2.text = "Rating: —";
            if (Type2 != null)       Type2.text       = "Type: —";
            if (compareCoachButton2 != null) compareCoachButton2.interactable = false;
            if (specialtiesContainer2 != null)
                foreach (Transform child in specialtiesContainer2) Destroy(child.gameObject);
            return;
        }

        if (nameText2 != null)
            nameText2.text = "Name: " + coach.coach_name;

        if (salaryText2 != null)
        {
            float weeklySalary = (coach.salary * 1000000f) / 52f;
            salaryText2.text = "Salary: " + $"${weeklySalary.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}/wk";
        }

        if (ratingText2 != null)
            ratingText2.text = "Rating: " + $"{CalculateStarRating(coach.overall_rating)} Stars";

        if (Type2 != null)
            Type2.text = "Type: " + GetCoachTypeDisplayName(coach.coach_type);

        if (compareCoachButton2 != null)
            compareCoachButton2.interactable = HasSlottedCoachForRole(coach.coach_type);

        UpdateSpecialtiesDisplay2(coach);
    }

    private bool HasSlottedCoachForRole(string coachType)
    {
        var state = CoachesService.GetTeamState();
        if (state == null) return false;

        string slottedId = coachType switch
        {
            "O" => state.offence_coach,
            "D" => state.defence_coach,
            "S" => state.special_teams_coach,
            _ => null
        };
        return !string.IsNullOrEmpty(slottedId);
    }
    private void UpdateSpecialtiesDisplay1(CoachDatabaseRecord coach)
    {
        if (specialtiesContainer1 == null || specialtyPrefab1 == null) return;
        foreach (Transform child in specialtiesContainer1)
            Destroy(child.gameObject);
        foreach (var specialty in GetTopSpecialties(coach, 3))
        {
            var obj = Instantiate(specialtyPrefab1, specialtiesContainer1);
            var text = obj.GetComponent<TextMeshProUGUI>();
            if (text != null) text.text = $"{specialty.key}: {specialty.value}%";
        }
    }

    private void UpdateSpecialtiesDisplay2(CoachDatabaseRecord coach)
    {
        if (specialtiesContainer2 == null || specialtyPrefab2 == null) return;
        foreach (Transform child in specialtiesContainer2)
            Destroy(child.gameObject);
        foreach (var specialty in GetTopSpecialties(coach, 3))
        {
            var obj = Instantiate(specialtyPrefab2, specialtiesContainer2);
            var text = obj.GetComponent<TextMeshProUGUI>();
            if (text != null) text.text = $"{specialty.key}: {specialty.value}%";
        }
    }

    #endregion

    #region Helper Methods

    private List<CoachDatabaseRecord> FilterCoaches(List<CoachDatabaseRecord> coaches, string filter)
    {
        if (filter == "ALL") return new List<CoachDatabaseRecord>(coaches);
        return coaches
            .Where(c => string.Equals(c.coach_type, filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private List<CoachDatabaseRecord> GetRandomCoaches(List<CoachDatabaseRecord> coaches, int count)
    {
        var result = new List<CoachDatabaseRecord>();
        var pool = new List<CoachDatabaseRecord>(coaches);
        for (int i = 0; i < count && pool.Count > 0; i++)
        {
            int idx = UnityEngine.Random.Range(0, pool.Count);
            result.Add(pool[idx]);
            pool.RemoveAt(idx);
        }
        return result;
    }

    private bool IsSlotOccupied(string coachType)
    {
        var state = CoachesService.GetTeamState();
        if (state == null) return false;
        switch (coachType?.ToUpper())
        {
            case "O": return !string.IsNullOrEmpty(state.offence_coach);
            case "D": return !string.IsNullOrEmpty(state.defence_coach);
            case "S": return !string.IsNullOrEmpty(state.special_teams_coach);
            default:  return false;
        }
    }

    private List<SpecialtyEntry> GetTopSpecialties(CoachDatabaseRecord coach, int count)
    {
        var specialties = new List<SpecialtyEntry>();

        switch (coach.coach_type?.ToUpper())
        {
            case "D":
                if (coach.run_defence > 0)         specialties.Add(new SpecialtyEntry { key = "Run Defense",         value = CalculateBonus(coach.run_defence) });
                if (coach.pressure_control > 0)    specialties.Add(new SpecialtyEntry { key = "Pressure Control",    value = CalculateBonus(coach.pressure_control) });
                if (coach.coverage_discipline > 0) specialties.Add(new SpecialtyEntry { key = "Coverage Discipline", value = CalculateBonus(coach.coverage_discipline) });
                if (coach.turnover > 0)            specialties.Add(new SpecialtyEntry { key = "Turnover Generation", value = CalculateBonus(coach.turnover) });
                break;
            case "O":
                if (coach.passing_efficiency > 0)  specialties.Add(new SpecialtyEntry { key = "Passing Efficiency",  value = CalculateBonus(coach.passing_efficiency) });
                if (coach.rush > 0)                specialties.Add(new SpecialtyEntry { key = "Rushing Attack",       value = CalculateBonus(coach.rush) });
                if (coach.red_zone_conversion > 0) specialties.Add(new SpecialtyEntry { key = "Red Zone Conversion", value = CalculateBonus(coach.red_zone_conversion) });
                if (coach.play_variation > 0)      specialties.Add(new SpecialtyEntry { key = "Play Variation",      value = CalculateBonus(coach.play_variation) });
                break;
            case "S":
                if (coach.field_goal_accuracy > 0) specialties.Add(new SpecialtyEntry { key = "Field Goal Accuracy", value = CalculateBonus(coach.field_goal_accuracy) });
                if (coach.kickoff_instance > 0)    specialties.Add(new SpecialtyEntry { key = "Kickoff Distance",    value = CalculateBonus(coach.kickoff_instance) });
                if (coach.return_speed > 0)        specialties.Add(new SpecialtyEntry { key = "Return Speed",        value = CalculateBonus(coach.return_speed) });
                if (coach.return_coverage > 0)     specialties.Add(new SpecialtyEntry { key = "Return Coverage",     value = CalculateBonus(coach.return_coverage) });
                break;
        }

        specialties.Sort((a, b) => b.value.CompareTo(a.value));
        return specialties.GetRange(0, Mathf.Min(count, specialties.Count));
    }

    private int CalculateBonus(float statValue) =>
        Mathf.RoundToInt(Mathf.Clamp(statValue * 5f, 0f, 50f));

    private int CalculateStarRating(float overallRating) =>
        Mathf.RoundToInt(Mathf.Clamp(overallRating, 1f, 5f));

    private string GetCoachTypeDisplayName(string coachType)
    {
        switch (coachType?.ToUpper())
        {
            case "D": return "Defense";
            case "O": return "Offense";
            case "S": return "Special Teams";
            default:  return "Unknown";
        }
    }

    #endregion

    #region Public Methods (Button Handlers)

    public void HireCoach1()
    {
        if (dbCoach1 == null || string.IsNullOrEmpty(dbCoach1.coach_id))
        {
            Debug.LogWarning("[CoachHiringMarket] No coach in slot 1 to hire.");
            return;
        }

        if (IsSlotOccupied(dbCoach1.coach_type))
        {
            ConfirmReplaceAndHire(dbCoach1);
            return;
        }

        if (!CanAffordHire(dbCoach1))
            return;

        if (CoachesService.TryHireCoach(teamId, dbCoach1.coach_id, out var hired, PlayerIdProvider.Get()))
        {
            Debug.Log($"[CoachHiringMarket] Successfully hired: {hired.coach_name}");
            UpdateBudgetDisplay();
        }
        else
        {
            Debug.LogWarning($"[CoachHiringMarket] Failed to hire {dbCoach1.coach_name} — insufficient funds or invalid coach.");
        }
    }

    public void HireCoach2()
    {
        if (dbCoach2 == null || string.IsNullOrEmpty(dbCoach2.coach_id))
        {
            Debug.LogWarning("[CoachHiringMarket] No coach in slot 2 to hire.");
            return;
        }

        if (IsSlotOccupied(dbCoach2.coach_type))
        {
            ConfirmReplaceAndHire(dbCoach2);
            return;
        }

        if (!CanAffordHire(dbCoach2))
            return;

        if (CoachesService.TryHireCoach(teamId, dbCoach2.coach_id, out var hired, PlayerIdProvider.Get()))
        {
            Debug.Log($"[CoachHiringMarket] Successfully hired: {hired.coach_name}");
            UpdateBudgetDisplay();
        }
        else
        {
            Debug.LogWarning($"[CoachHiringMarket] Failed to hire {dbCoach2.coach_name} — insufficient funds or invalid coach.");
        }
    }

    // Empty slot: if the player can't pay, tell them in a popup instead of only logging a warning.
    private bool CanAffordHire(CoachDatabaseRecord coach)
    {
        int hireCost = Mathf.RoundToInt(coach.salary * 1_000_000f / 52f);
        var wallet = new EconomyService().GetWallet(PlayerIdProvider.Get());
        long coins = wallet != null ? wallet.coins : 0;
        if (coins >= hireCost) return true;

        string Fmt(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        CoachConfirmPopup.Show(transform, "Not Enough Coins",
            $"You can't afford {coach.coach_name}.\n\nHiring costs {Fmt(hireCost)} coins. You have {Fmt(coins)}.",
            false, null);
        return false;
    }

    // Option 1: hiring into a filled slot asks first, then fires the current coach (normal refund) and hires.
    private void ConfirmReplaceAndHire(CoachDatabaseRecord newCoach)
    {
        string type = newCoach.coach_type;
        string typeName = GetCoachTypeDisplayName(type);

        if (!CoachesService.TryGetFireRefundPreview(type, out var currentName, out int refund, PlayerIdProvider.Get()))
        {
            Debug.LogWarning($"[CoachHiringMarket] Could not read the current {typeName} coach.");
            return;
        }

        int hireCost = Mathf.RoundToInt(newCoach.salary * 1_000_000f / 52f);
        var wallet = new EconomyService().GetWallet(PlayerIdProvider.Get());
        long coins = wallet != null ? wallet.coins : 0;
        bool canAfford = coins + refund >= hireCost;

        string Fmt(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        string message = canAfford
            ? $"Replace {currentName} with {newCoach.coach_name}?\n\n{currentName} will be fired and you get {Fmt(refund)} coins back.\n{newCoach.coach_name} costs {Fmt(hireCost)} coins."
            : $"You can't afford {newCoach.coach_name}.\n\nHiring costs {Fmt(hireCost)} coins. You have {Fmt(coins)} plus a {Fmt(refund)} coin refund from firing {currentName}.";

        CoachConfirmPopup.Show(transform, $"Replace {typeName} Coach", message, canAfford, () =>
        {
            if (!CoachesService.FireCoach(type, PlayerIdProvider.Get()))
            {
                Debug.LogWarning($"[CoachHiringMarket] Could not fire {currentName}; hire cancelled.");
                return;
            }

            if (CoachesService.TryHireCoach(teamId, newCoach.coach_id, out var hired, PlayerIdProvider.Get()))
                Debug.Log($"[CoachHiringMarket] Replaced {currentName} with {hired.coach_name}.");
            else
                Debug.LogError($"[CoachHiringMarket] Fired {currentName} but hiring {newCoach.coach_name} failed.");

            UpdateBudgetDisplay();
        });
    }

    public CoachDatabaseRecord GetCoach(int slot) => slot == 1 ? dbCoach1 : dbCoach2;

    // Kept for legacy scene wiring compatibility.
    public void Initialize(CoachType type) { }

    #endregion
}
