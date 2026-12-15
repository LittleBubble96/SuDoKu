using System;
using System.Collections.Generic;
using GameConfig.trophy;
using GameLogic.Data;

namespace GameLogic.Sudoku
{
    public enum SudokuTrophyState { NotObtained, InProgress, NotStarted, Obtained }

    /// <summary>提供状态、原始多语言 Key 和图标资源名，展示层负责翻译与加载资源。</summary>
    public sealed class SudokuTrophyProgress
    {
        public ConfTrophy Config { get; }
        public int CompletedDays { get; }
        public int RequiredDays { get; }
        public SudokuTrophyState State { get; }
        public string AwardedDate { get; }
        public bool IsObtained => State == SudokuTrophyState.Obtained;
        public string Icon => IsObtained ? Config.IconObtained : Config.IconNotObtained;

        internal SudokuTrophyProgress(ConfTrophy config, int completed, int required, SudokuTrophyState state, string awardedDate)
        {
            Config = config; CompletedDays = completed; RequiredDays = required; State = state; AwardedDate = awardedDate;
        }
    }

    /// <summary>从每日挑战记录统计月进度，已获得奖杯按配置 ID 永久保存，不创建或操作 UI。</summary>
    public sealed class SudokuTrophyManager
    {
        private readonly GameCacheData _data;
        private readonly Func<DateTime> _clock;
        private readonly List<ConfTrophy> _configs = new List<ConfTrophy>();
        private readonly Dictionary<int, ConfTrophy> _byId = new Dictionary<int, ConfTrophy>();
        private readonly Dictionary<int, ConfTrophy> _byMonth = new Dictionary<int, ConfTrophy>();
        private readonly Dictionary<int, SudokuTrophyAward> _awards = new Dictionary<int, SudokuTrophyAward>();
        private readonly List<int> _years = new List<int>();
        private readonly Dictionary<int, int> _counts = new Dictionary<int, int>();
        private readonly HashSet<DateTime> _completedDates = new HashSet<DateTime>();
        private int _generatedThrough = SudokuDailyRules.FirstDate.Year;
        private DateTime _countedThrough;
        public IReadOnlyList<int> Years { get; }

        public SudokuTrophyManager(IEnumerable<ConfTrophy> configs, GameCacheData data, Func<DateTime> clock)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _data.InitAll();
            foreach (var config in configs ?? Array.Empty<ConfTrophy>()) AddConfig(config);
            SortCatalog();
            Years = _years.AsReadOnly();
            foreach (var award in _data.trophyAwards)
                if (award != null && award.id > 0 && !_awards.ContainsKey(award.id)) _awards.Add(award.id, award);
            RefreshAwards(reconcile: true);
        }

        private void AddConfig(ConfTrophy config)
        {
            Validate(config);
            int key = MonthKey(config.Year, config.Month);
            if (_byId.ContainsKey(config.Id) || _byMonth.ContainsKey(key))
                throw new ArgumentException("奖杯 ID 或年月重复: " + config.Id);
            _configs.Add(config);
            _byId.Add(config.Id, config);
            _byMonth.Add(key, config);
            if (!_years.Contains(config.Year)) _years.Add(config.Year);
        }

        private void SortCatalog()
        {
            _years.Sort();
            _configs.Sort((a, b) =>
            {
                if (a.Year != b.Year) return a.Year.CompareTo(b.Year);
                if (a.SortOrder != b.SortOrder) return a.SortOrder.CompareTo(b.SortOrder);
                return a.Month.CompareTo(b.Month);
            });
        }

        private void ExtendCalendar(int year)
        {
            if (year <= _generatedThrough) return;
            int first = SudokuDailyRules.FirstDate.Year;
            // 仅完整的首年表作为循环模板，后续手工配置优先。
            for (int month = 1; month <= 12; month++)
                if (!_byMonth.ContainsKey(MonthKey(first, month)))
                {
                    _generatedThrough = year;
                    return;
                }

            for (int y = _generatedThrough + 1; y <= year; y++)
                for (int month = 1; month <= 12; month++)
                {
                    int key = MonthKey(y, month);
                    if (_byMonth.ContainsKey(key) || _byId.ContainsKey(key)) continue;
                    AddConfig(new ConfTrophy(_byMonth[MonthKey(first, month)], y));
                }
            _generatedThrough = year;
        }

        public SudokuTrophyProgress Get(int id)
        {
            var today = _clock().Date;
            return _byId.TryGetValue(id, out var config) ? Progress(config, today) : null;
        }

        public SudokuTrophyProgress GetForMonth(int year, int month)
        {
            if (year < SudokuDailyRules.FirstDate.Year || year > 9999 || month < 1 || month > 12) return null;
            return _byMonth.TryGetValue(MonthKey(year, month), out var config) ? Get(config.Id) : null;
        }

        public IReadOnlyList<SudokuTrophyProgress> GetForYear(int year)
        {
            var result = new List<SudokuTrophyProgress>();
            var today = _clock().Date;
            foreach (var config in _configs) if (config.Year == year) result.Add(Progress(config, today));
            return result.AsReadOnly();
        }

        public int CollectedCount(int year)
        {
            int count = 0;
            foreach (var config in _configs) if (config.Year == year && _awards.ContainsKey(config.Id)) count++;
            return count;
        }

        public int CompletedDays(DateTime month)
        {
            _counts.TryGetValue(MonthKey(month.Year, month.Month), out int days);
            return days;
        }

        internal bool RefreshAwards(DateTime? completedDate = null, string roundId = null, bool reconcile = false)
        {
            var today = _clock().Date;
            if (reconcile || today != _countedThrough)
            {
                if (today.Year > _generatedThrough)
                {
                    ExtendCalendar(today.Year);
                    SortCatalog();
                }
                RebuildCounts(today);
                bool changed = false;
                foreach (var config in _configs)
                    changed |= TryAward(config, today, null);
                return changed;
            }

            if (!completedDate.HasValue || completedDate.Value.Date > today) return false;
            DateTime date = completedDate.Value.Date;
            CountDate(date);
            return _byMonth.TryGetValue(MonthKey(date.Year, date.Month), out var current)
                && TryAward(current, today, roundId);
        }

        private bool TryAward(ConfTrophy config, DateTime today, string roundId)
        {
            if (_awards.ContainsKey(config.Id) || new DateTime(config.Year, config.Month, 1) > today) return false;
            int required = RequiredDays(config);
            if (CompletedDays(config) < required) return false;
            GrantAward(config.Id, today);
            var month = new DateTime(config.Year, config.Month, 1);
            int actual = CompletedDays(month);
            if (actual >= required)
            {
                var bi = GameSDK.BiManager.DailyTrophyAwarded;
                bi.SetData(config.Id, month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                    actual, required, SudokuDailyRules.DateKey(today),
                    roundId == null ? "reconcile" : "challenge_complete", roundId);
                bi.Report();
            }
            return true;
        }

        private void GrantAward(int id, DateTime today)
        {
            var award = new SudokuTrophyAward { id = id, awardedDate = SudokuDailyRules.DateKey(today) };
            _awards.Add(id, award);
            _data.trophyAwards.Add(award);
        }

#if !TE_RELEASE
        internal void ClearAwards()
        {
            RebuildCounts(_clock().Date);
            _awards.Clear();
            _data.trophyAwards.Clear();
            _data.trophyProgressOverrides.Clear();
        }

        internal void DebugGrant(int yearMonth)
        {
            var config = GetDebugConfig(yearMonth);
            if (!_awards.ContainsKey(config.Id)) GrantAward(config.Id, _clock().Date);
        }

        internal void DebugSetProgress(int yearMonth, int completedDays)
        {
            var config = GetDebugConfig(yearMonth);
            int required = RequiredDays(config);
            if (completedDays < 0 || completedDays > required)
                throw new ArgumentOutOfRangeException(nameof(completedDays), $"奖杯进度请输入 0～{required} 天。");

            var today = _clock().Date;
            SetProgressOverride(config, completedDays);
            if (completedDays == required)
            {
                if (!_awards.ContainsKey(config.Id)) GrantAward(config.Id, today);
            }
            else if (_awards.Remove(config.Id))
            {
                _data.trophyAwards.RemoveAll(award => award?.id == config.Id);
            }
        }

        internal void DebugClear(int? yearMonth)
        {
            if (yearMonth.HasValue)
            {
                DebugSetProgress(yearMonth.Value, 0);
                return;
            }

            ClearAwards();
            // 奖杯清零后仍保留每日记录，避免读档或保存时按原记录补发。
            foreach (var config in _configs)
                if (_counts.ContainsKey(MonthKey(config.Year, config.Month))) SetProgressOverride(config, 0);
        }

        private ConfTrophy GetDebugConfig(int yearMonth) => _byMonth.TryGetValue(yearMonth, out var config)
            ? config : throw new ArgumentException($"{yearMonth} 没有奖杯配置，请输入配置中的年月（如 202611）。");

        private GameCacheData.TrophyProgressOverride GetProgressOverride(int id) =>
            _data.trophyProgressOverrides.Find(entry => entry?.id == id);

        private void SetProgressOverride(ConfTrophy config, int completedDays)
        {
            var entry = GetProgressOverride(config.Id);
            if (entry == null)
            {
                entry = new GameCacheData.TrophyProgressOverride { id = config.Id };
                _data.trophyProgressOverrides.Add(entry);
            }
            entry.completedDays = completedDays;
            _counts.TryGetValue(MonthKey(config.Year, config.Month), out entry.dailyCompletedAtOverride);
        }
#endif

        private int CompletedDays(ConfTrophy config)
        {
            _counts.TryGetValue(MonthKey(config.Year, config.Month), out int completed);
#if !TE_RELEASE
            var progressOverride = GetProgressOverride(config.Id);
            if (progressOverride != null)
            {
                int newCompletions = Math.Max(0, completed - progressOverride.dailyCompletedAtOverride);
                return Math.Min(RequiredDays(config), progressOverride.completedDays + newCompletions);
            }
#endif
            return completed;
        }

        private SudokuTrophyProgress Progress(ConfTrophy config, DateTime today)
        {
            int completed = CompletedDays(config);
            _awards.TryGetValue(config.Id, out var award);
            var month = new DateTime(config.Year, config.Month, 1);
            var state = SudokuTrophyState.NotObtained;
            if (award != null) state = SudokuTrophyState.Obtained;
            else if (month > today && completed == 0) state = SudokuTrophyState.NotStarted;
            else if (month == SudokuDailyRules.Month(today)) state = SudokuTrophyState.InProgress;
            return new SudokuTrophyProgress(config, completed, RequiredDays(config), state, award?.awardedDate);
        }

        private void RebuildCounts(DateTime today)
        {
            _counts.Clear();
            _completedDates.Clear();
            foreach (var record in _data.dailyChallenges)
                if (record?.completed == true && SudokuDailyRules.TryParseDate(record.date, out var date) && date <= today)
                    CountDate(date);
            _countedThrough = today;
        }

        private void CountDate(DateTime date)
        {
            if (!_completedDates.Add(date)) return;
            int key = MonthKey(date.Year, date.Month);
            _counts.TryGetValue(key, out int count);
            _counts[key] = count + 1;
        }

        private static int MonthKey(int year, int month) => year * 100 + month;
        private static int RequiredDays(ConfTrophy config) => config.UnlockType == ETrophyUnlockType.AllDailyChallengesInMonth ? DateTime.DaysInMonth(config.Year, config.Month) : config.UnlockValue;
        private static void Validate(ConfTrophy config)
        {
            if (config == null || config.Id <= 0 || config.Year < SudokuDailyRules.FirstDate.Year || config.Year > 9999 || config.Month < 1 || config.Month > 12)
                throw new ArgumentException("奖杯配置的 ID、年份或月份无效。");
            if (string.IsNullOrWhiteSpace(config.IconObtained) || string.IsNullOrWhiteSpace(config.IconNotObtained) || string.IsNullOrWhiteSpace(config.NameKey) || string.IsNullOrWhiteSpace(config.DescriptionKey))
                throw new ArgumentException("奖杯图标或多语言 Key 为空: " + config.Id);
            bool valid = config.UnlockType == ETrophyUnlockType.AllDailyChallengesInMonth ? config.UnlockValue == 0 :
                config.UnlockType == ETrophyUnlockType.DailyChallengeCountInMonth && config.UnlockValue > 0 && config.UnlockValue <= DateTime.DaysInMonth(config.Year, config.Month);
            if (!valid) throw new ArgumentException("奖杯解锁条件或条件值无效: " + config.Id);
        }
    }
}
