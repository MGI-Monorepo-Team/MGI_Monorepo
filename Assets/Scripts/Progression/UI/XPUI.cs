using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;


    public class XPUI : MonoBehaviour
    {
        public TextMeshProUGUI currentXPText;
        public Transform xpListParent;
        public GameObject xpEntryPrefab;

        [Header("XP Chart (VIEW XP CHART button)")]
        public TextMeshProUGUI chartToggleButtonLabel;
        [SerializeField] private float chartRowHeight = 160f;
        [SerializeField] private float chartBarWidth = 28f;
        [SerializeField] private Color chartBarGainColor = new Color(0.4549f, 0.7529f, 0.9882f); // #74C0FC, matches the list view's XP-gain color
        [SerializeField] private Color chartBarLossColor = new Color(1f, 0.4196f, 0.4196f); // #FF6B6B, matches the list view's loss color

        // 36pt (Test_Row.prefab's list-view size) turned out too wide for a ~44px
        // bar column - with several bars in a row, neighboring value labels
        // overlapped into an unreadable jumble. 20pt is the compromise: still well
        // clear of the earlier blur (which came from forced Bold faking a weight
        // this pixel font doesn't have, not from being small - see NoWrap fix
        // below), but narrow enough to fit "+27" within one column without
        // colliding with its neighbors.
        [SerializeField] private float chartValueFontSize = 20f;
        private const float ChartValueLabelHeight = 26f;
        private const float ChartIndexLabelHeight = 24f;
        // 10pt made the "W3" labels unreadable in the pixel font.
        private const float ChartIndexLabelFontSize = 18f;

        // The three lines under the history, which used to be fixed scene text. If left
        // unassigned they are found by name next to currentXPText.
        public TextMeshProUGUI nextTierText;
        public TextMeshProUGUI unlocksText;
        public TextMeshProUGUI tiersReachedText;

        // As many bar columns as the chart area holds. Career XP spans seasons, so without a
        // limit the newest weeks ran off the right-hand edge.
        public const int MaxChartWeeks = 16;

        private bool _showingChart;

        void OnEnable()
        {
            if (SeasonManager.Instance != null)
                SeasonManager.Instance.OnSeasonDataUpdated += Refresh;
            else
                StartCoroutine(WaitAndSubscribe());
        }

        void OnDisable()
        {
            if (SeasonManager.Instance != null)
                SeasonManager.Instance.OnSeasonDataUpdated -= Refresh;
        }

        private System.Collections.IEnumerator WaitAndSubscribe()
        {
            while (SeasonManager.Instance == null)
                yield return null;
            SeasonManager.Instance.OnSeasonDataUpdated += Refresh;
            Refresh();
        }

        /// <summary>
        /// Flips between the XP history list and the per-week XP bar chart, both
        /// rendered into the same scroll view content. Wired to the XP screen's
        /// "VIEW XP CHART" button OnClick.
        /// </summary>
        public void ToggleChartView()
        {
            _showingChart = !_showingChart;
            if (chartToggleButtonLabel != null)
                chartToggleButtonLabel.text = _showingChart ? "VIEW XP LIST" : "VIEW XP CHART";
            Refresh();
        }

        public void Refresh()
        {
            if (_showingChart) RefreshXpChart();
            else RefreshXPHistory();
        }

        /// <summary>
        /// Resets to the list view and refreshes it. Called on screen entry
        /// (ScreenManager.ShowXP) so every visit to the XP screen starts from a
        /// predictable default, regardless of which view was showing last time.
        /// </summary>
        public void ResetToListView()
        {
            _showingChart = false;
            if (chartToggleButtonLabel != null)
                chartToggleButtonLabel.text = "VIEW XP CHART";
            RefreshXPHistory();
        }

        public void RefreshXPHistory()
        {
            if (xpListParent == null || xpEntryPrefab == null) return;

            var state = GetProgressionState();
            UpdateHeader(state);
            ClearListParent();

            var prog = state?.xp_history;
            if (prog == null || prog.Count == 0)
            {
                ShowEmptyState();
                return;
            }

            // A week can hold several entries (its match, its training grant, any CCAS
            // duplicates), so the label comes from the week number, not the row position.
            var weeks = WeekNumbers(prog);

            // Create new entries (Iterate backwards to show NEWEST first)
            for (int i = prog.Count - 1; i >= 0; i--)
            {
                var entry = prog[i];

                var go = Instantiate(xpEntryPrefab, xpListParent);
                var texts = go.GetComponentsInChildren<TextMeshProUGUI>();

                if (texts.Length >= 3)
                {
                    texts[0].text = $"Week {weeks[i]}";

                    texts[1].text = FormatResult(entry.source);

                    string color = entry.xp_gained > 0 ? "#74C0FC" : "#FF6B6B";
                    texts[2].text = $"<color={color}>+{XpFormat.ToDisplay(entry.xp_gained)} XP</color>";
                    Debug.Log("XPUI three text fields found");
                }
                else if (texts.Length == 1)
                {
                    texts[0].text = $"{FormatResult(entry.source)}: +{XpFormat.ToDisplay(entry.xp_gained)}";
                    Debug.Log("XPUI single text field found");
                }
            }
        }

        /// <summary>
        /// Week number for each history entry. A new week starts at every match entry, and the
        /// week's other entries (its weekly training grant, any CCAS duplicates opened before the
        /// next match) belong to it. Entries before the first match count as week 1.
        /// </summary>
        public static List<int> WeekNumbers(IReadOnlyList<XpHistoryEntry> entries)
        {
            ComputeWeeks(entries, out var weeks, out _);
            return weeks;
        }

        /// <summary>
        /// XP summed per week (full precision), in order - one bar per week for the chart.
        /// XP is career XP, so the history spans several seasons: bars are grouped by played
        /// week (not by the "Week N" label, which restarts every season) and keep that label.
        /// </summary>
        public static List<KeyValuePair<int, float>> TotalsByWeek(IReadOnlyList<XpHistoryEntry> entries)
        {
            ComputeWeeks(entries, out var weeks, out var groups);
            var totals = new List<KeyValuePair<int, float>>();
            int lastGroup = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                if (totals.Count > 0 && groups[i] == lastGroup)
                    totals[totals.Count - 1] = new KeyValuePair<int, float>(weeks[i], totals[totals.Count - 1].Value + entries[i].xp_gained);
                else
                    totals.Add(new KeyValuePair<int, float>(weeks[i], entries[i].xp_gained));
                lastGroup = groups[i];
            }
            return totals;
        }

        // weeks: the "Week N" label, counted from 1 within each season. groups: a counter that
        // advances at every match entry, so entries of the same played week share a group even
        // when two seasons' week numbers happen to match.
        private static void ComputeWeeks(IReadOnlyList<XpHistoryEntry> entries, out List<int> weeks, out List<int> groups)
        {
            weeks = new List<int>(entries.Count);
            groups = new List<int>(entries.Count);
            int week = 0;
            int group = 0;
            string season = null;
            foreach (var entry in entries)
            {
                if (SeasonManager.IsMatchSource(entry.source))
                {
                    group++;
                    string entrySeason = SeasonIdOf(entry);
                    // A match from a different season starts that season's week 1. Entries
                    // without a season id (older saves, tests) stay in the current season.
                    if (entrySeason != null && season != null && entrySeason != season) week = 0;
                    if (entrySeason != null) season = entrySeason;
                    week++;
                }
                weeks.Add(Mathf.Max(1, week));
                groups.Add(group);
            }
        }

        /// <summary>
        /// Season id embedded in a season-scoped grant's event id ("{season}:week:N:match",
        /// "{season}:week:N:training", "{season}:season_reward"), or null for any other entry.
        /// </summary>
        public static string SeasonIdOf(XpHistoryEntry entry)
        {
            string id = entry?.id;
            if (string.IsNullOrEmpty(id)) return null;

            int cut = id.IndexOf(":week:", System.StringComparison.Ordinal);
            if (cut < 0) cut = id.IndexOf(":season_reward", System.StringComparison.Ordinal);
            return cut > 0 ? id.Substring(0, cut) : null;
        }

        /// <summary>
        /// Builds a per-week XP bar chart entirely at runtime (mirroring how
        /// RefreshXPHistory() instantiates list rows) into the same scroll view
        /// content used by the list, so it needs no dedicated scene UI of its own.
        /// One bar per week: its height is that week's XP (match + training), not a running
        /// total. The list view shows the per-source breakdown.
        /// </summary>
        private void RefreshXpChart()
        {
            if (xpListParent == null) return;

            var state = GetProgressionState();
            UpdateHeader(state);
            ClearListParent();

            var entries = state?.xp_history;
            if (entries == null || entries.Count == 0)
            {
                ShowEmptyState();
                return;
            }

            // Bar heights use the full-precision weekly total so proportions stay accurate;
            // only the printed labels are rounded to whole numbers.
            var allWeeks = TotalsByWeek(entries);
            var weekTotals = allWeeks.Skip(Mathf.Max(0, allWeeks.Count - MaxChartWeeks)).ToList();
            float maxGain = Mathf.Max(1f, weekTotals.Max(t => Mathf.Abs(t.Value)));
            float barAreaHeight = Mathf.Max(10f, chartRowHeight - ChartValueLabelHeight - ChartIndexLabelHeight);

            var row = new GameObject("ChartRow", typeof(RectTransform), typeof(LayoutElement), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(xpListParent, false);

            var rowLayout = row.GetComponent<LayoutElement>();
            rowLayout.preferredHeight = chartRowHeight;
            rowLayout.minHeight = chartRowHeight;

            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.childAlignment = TextAnchor.LowerCenter;
            hlg.spacing = 8;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            for (int i = 0; i < weekTotals.Count; i++)
            {
                int week = weekTotals[i].Key;
                float weekXp = weekTotals[i].Value;

                // Each bar gets its own fixed-size column so a value label can sit
                // above it and a week label below it, without fighting the row's
                // HorizontalLayoutGroup (which only controls x-position, not sizing -
                // see the sizeDelta comment below).
                var column = new GameObject($"BarColumn_{i}", typeof(RectTransform));
                var columnRt = column.GetComponent<RectTransform>();
                columnRt.SetParent(row.transform, false);
                columnRt.sizeDelta = new Vector2(chartBarWidth + 16f, chartRowHeight);

                float heightRatio = Mathf.Abs(weekXp) / maxGain;
                float barPixelHeight = Mathf.Max(2f, heightRatio * barAreaHeight);

                var barGO = new GameObject("Bar", typeof(RectTransform), typeof(Image));
                var barRt = barGO.GetComponent<RectTransform>();
                barRt.SetParent(columnRt, false);
                barRt.anchorMin = barRt.anchorMax = new Vector2(0.5f, 0f);
                barRt.pivot = new Vector2(0.5f, 0f);
                barRt.anchoredPosition = new Vector2(0, ChartIndexLabelHeight);
                // childControlWidth/childControlHeight are off on the row's
                // HorizontalLayoutGroup, so it positions each column using its actual
                // RectTransform size but never applies LayoutElement.preferred* to
                // it - size has to be set directly here, or every bar renders at the
                // same default size regardless of this loop's math.
                barRt.sizeDelta = new Vector2(chartBarWidth, barPixelHeight);
                barGO.GetComponent<Image>().color = weekXp >= 0 ? chartBarGainColor : chartBarLossColor;

                CreateChartLabel(columnRt, "ValueLabel", $"+{XpFormat.ToDisplay(weekXp)}",
                    new Vector2(0, ChartIndexLabelHeight + barPixelHeight + 2f), ChartValueLabelHeight, chartValueFontSize, Color.white);

                // The week number matches the list view's "Week N" labels (both come from
                // WeekNumbers) - per the reviewed spec, the chart's bars are grouped by week.
                CreateChartLabel(columnRt, "WeekLabel", $"W{week}",
                    Vector2.zero, ChartIndexLabelHeight, ChartIndexLabelFontSize, new Color(1f, 1f, 1f, 0.7f));
            }
        }

        /// <summary>
        /// Creates a small bottom-anchored TMP label (used for the XP-gained value
        /// above a bar, the source label below it, and the empty-state message),
        /// matching the screen's existing font so it doesn't look like a foreign element.
        /// </summary>
        private TextMeshProUGUI CreateChartLabel(RectTransform parent, string name, string text, Vector2 anchoredPosition, float height, float fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = new Vector2(0f, height);

            var label = go.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.color = color;
            // These are single-line captions in narrow bar columns - a fresh TMP
            // component defaults to word-wrap enabled, which at larger font sizes
            // breaks "+27" etc. onto a second line that spills down into the bar
            // below it instead of just overflowing sideways (harmless, since
            // nothing here is clipped by a mask).
            label.textWrappingMode = TextWrappingModes.NoWrap;
            if (currentXPText != null) label.font = currentXPText.font;
            return label;
        }

        private void ClearListParent()
        {
            for (int i = xpListParent.childCount - 1; i >= 0; i--)
            {
                Transform child = xpListParent.GetChild(i);
                child.SetParent(null); // Important: Detach from layout first
                Destroy(child.gameObject);
            }
        }

        /// <summary>
        /// The lines under the XP history: the next tier and its XP, what it unlocks (or, on the
        /// top tier, what the current one did), and how many tiers have been reached. All from
        /// progression.json. False if the tier is unknown.
        /// </summary>
        public static bool DescribeTiers(IReadOnlyDictionary<string, TierData> tiers, string currentTierKey,
            out string nextTier, out string unlocks, out string reached)
        {
            nextTier = unlocks = reached = null;
            if (tiers == null || string.IsNullOrEmpty(currentTierKey) || !tiers.TryGetValue(currentTierKey, out var current))
                return false;

            var next = tiers.Values.Where(t => t.min_xp > current.min_xp).OrderBy(t => t.min_xp).FirstOrDefault();
            nextTier = next != null ? $"Next Tier: {next.display_name} at {next.min_xp} XP" : "Highest Tier Reached";

            var features = (next ?? current).unlock_features;
            unlocks = features == null || features.Count == 0
                ? string.Empty
                : (next != null ? "Unlocks: " : "Unlocked: ") + string.Join(", ", features.Select(f => f.Replace('_', ' ')));

            reached = $"Tiers Reached: {tiers.Values.Count(t => t.min_xp <= current.min_xp)} of {tiers.Count}";
            return true;
        }

        private void UpdateTierLines(PlayerProgressionState state)
        {
            var screen = currentXPText != null ? currentXPText.transform.parent : null;
            if (nextTierText == null) nextTierText = FindText(screen, "Goals Panel/GoalsTitle");
            if (unlocksText == null) unlocksText = FindText(screen, "Goals Panel/GoalsList");
            if (tiersReachedText == null) tiersReachedText = FindText(screen, "GoalsList (1)");

            var service = ProgressionService.Instance;
            if (service == null) return;

            if (!DescribeTiers(service.GetAllTiers(), state?.current_tier ?? "rookie",
                    out var nextTier, out var unlocks, out var reached))
                return;

            if (nextTierText != null) nextTierText.text = nextTier;
            if (unlocksText != null)
            {
                // One line: wrapped, the top tier's list ran into the line below it.
                unlocksText.textWrappingMode = TextWrappingModes.NoWrap;
                unlocksText.text = unlocks;
            }
            if (tiersReachedText != null) tiersReachedText.text = reached;
        }

        private static TextMeshProUGUI FindText(Transform screen, string path)
        {
            var found = screen != null ? screen.Find(path) : null;
            return found != null ? found.GetComponent<TextMeshProUGUI>() : null;
        }

        private void UpdateHeader(PlayerProgressionState state)
        {
            UpdateTierLines(state);

            if (currentXPText == null) return;
            int xp = XpFormat.ToDisplay(state?.current_xp ?? 0f);
            string tier = state?.current_tier ?? "rookie";
            currentXPText.text = $"Total XP: {xp}, Tier: {FormatTierLabel(tier)}";
        }

        /// <summary>
        /// Reads the current player's progression state straight from
        /// ProgressionService - the same source the integration tests assert
        /// against - rather than through SeasonManager's XpHistoryEntries/PlayerXP/
        /// PlayerTier wrapper properties. SeasonManager is still consulted for the
        /// player_id itself (that's genuinely where "who is the current player"
        /// lives, via the active season's player team), just not for the XP data.
        /// </summary>
        private PlayerProgressionState GetProgressionState()
        {
            var playerId = SeasonManager.Instance?.PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return null;
            return ProgressionService.Instance?.GetState(playerId, createIfMissing: false);
        }

        private void ShowEmptyState()
        {
            if (xpListParent == null) return;
            CreateChartLabel((RectTransform)xpListParent, "EmptyState", "No XP earned yet",
                Vector2.zero, 40f, 16, new Color(1f, 1f, 1f, 0.6f));
        }

        private static string FormatTierLabel(string tier)
        {
            if (string.IsNullOrEmpty(tier)) return "Unknown";
            var spaced = tier.Replace('_', ' ');
            return char.ToUpper(spaced[0]) + spaced.Substring(1);
        }

        // Helper function to clean up the source string
        private string FormatResult(string sourceRaw)
        {
            if (string.IsNullOrEmpty(sourceRaw)) return "Unknown";

            string lower = sourceRaw.ToLower();

            if (lower.Contains("loss")) return "Match Loss";
            if (lower.Contains("win")) return "Match Win";

            // Fallback: the raw key as words, so "season_reward" reads "Season Reward".
            return string.Join(" ", sourceRaw.Split(new[] { '_' }, System.StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpper(word[0]) + word.Substring(1)));
        }
    }
