using System;
using System.Collections.Generic;
using System.Text;
using TEngine;
using GameLogic.Data;

namespace GameLogic.Sudoku
{
    /// <summary>统一协调玩家操作和 GM 操作；界面通过框架事件刷新已有控件。</summary>
    public sealed class SudokuGameController
    {
        private readonly SudokuPack[] _packs;
        public const int HintCoinCost = 100;
        public const int SettlementRequiredWins = 6;
        private readonly GameCacheManager _cache;
        private readonly GameCacheData _data;
        private readonly Func<DateTime> _clock;
        private readonly Dictionary<string, SudokuDailySaveData> _daily = new Dictionary<string, SudokuDailySaveData>();
        private bool _hasActiveGame, _normalValid, _normalComplete;
        private bool _statisticsCounted, _hadMistake;
        private bool _completionProcessed;
        private int _mistakeCount, _totalMistakes, _hintCount;
        public SudokuScoringRules Scoring(SudokuDifficulty difficulty) => _scoring[(int)difficulty];
        private readonly SudokuScoringRules[] _scoring;
        public SudokuSettlementData Settlement => _data.settlement;
        public int SettlementProgress => _data.settlementProgress;
        public int SettlementProgressBefore { get; private set; }
        public SudokuSettlementData SettlementReward => _data.settlementReward;
        public bool CanClaimSettlementReward => SettlementProgress >= SettlementRequiredWins &&
            SettlementReward != null && !SettlementReward.IsClaimed;
        public string RoundId { get; private set; }
        public int MistakeCount => _mistakeCount;
        public int MistakeLimit => Session.Difficulty <= SudokuDifficulty.Intermediate ? 3 : 4;
        public bool IsAwaitingRevive => _hasActiveGame && !Session.IsComplete && _mistakeCount >= MistakeLimit;
        public int HintCount => _hintCount;
        public SudokuSession Session { get; private set; }
        public SudokuTrophyManager Trophies { get; }
        public SudokuStatisticsManager Statistics { get; }
        public DailyTaskManager DailyTasks { get; }
        public string Message { get; private set; }
        public int LevelRevision { get; private set; }
        public int SelectedCell { get; private set; } = -1;
        public bool NoteMode { get; private set; }
        public double ElapsedSeconds { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsSuspended { get; private set; }
        public bool IsAdShowing { get; private set; }
        public bool IsWindowActive { get; private set; } = true;
        public bool CanInteract => _hasActiveGame && IsWindowActive && !IsPaused && !IsSuspended && !IsAdShowing && !Session.IsComplete && !IsAwaitingRevive;
        public GamePropData Props { get; }
        public bool IsDaily { get; private set; }
        public DateTime DailyDate { get; private set; }
        public DateTime Today => _clock().Date;
        public bool HasNormalGame => _normalValid;
        public bool NormalIsComplete => _normalComplete;
        public SudokuDifficulty NormalDifficulty => _normalValid ? (SudokuDifficulty)_data.sudokuSaveData.difficulty : SudokuDifficulty.Quick;
        public double NormalElapsedSeconds => _normalValid ? _data.sudokuSaveData.elapsedSeconds : 0;

        public SudokuGameController(SudokuPack[] packs, GameCacheManager cache = null, Func<DateTime> clock = null, IEnumerable<GameConfig.trophy.ConfTrophy> trophyConfigs = null,
            IEnumerable<GameConfig.settlement.ConfSettlement> settlementConfigs = null)
        {
            _packs = (SudokuPack[])packs.Clone();
            _cache = cache;
            _data = cache?.CacheData ?? new GameCacheData();
            _data.InitAll();
            SettlementProgressBefore = _data.settlementProgress;
            _scoring = SudokuScoringRules.Load(settlementConfigs);
            Statistics = new SudokuStatisticsManager(_data);
            _clock = clock ?? (() => NetTimeSystem.Instance.GetNetTime());
            Props = _data.gamePropData;
            Session = new SudokuSession(_packs);
            var saved = _data.sudokuSaveData;
            if (Session.TryRestore(saved))
            {
                _hasActiveGame = _normalValid = true;
                _normalComplete = Session.IsComplete;
                RestorePlayState(saved);
            }
            else Session.BeginLevel(SudokuDifficulty.Quick, 0); // 首页占位，不分配新题、不推进游标。
            InitializePools();
            IndexDailyRecords();
            if (SudokuDailyRules.TryParseDate(_data.activeDailyDate, out var activeDate) && activeDate <= Today &&
                _daily.TryGetValue(_data.activeDailyDate, out var active) && !active.completed)
            {
                var candidate = NewSession();
                if (candidate.TryRestoreDaily(active.game) && !candidate.IsComplete && !active.game.completionProcessed)
                {
                    Session = candidate;
                    IsDaily = _hasActiveGame = true;
                    DailyDate = activeDate;
                    RestorePlayState(active.game);
                }
                else _data.activeDailyDate = null;
            }
            if (!IsDaily) _data.activeDailyDate = null;
            LevelRevision = 1;
            Message = "每行、每列、每个九宫格内，数字 1—9 不重复。";
            Trophies = new SudokuTrophyManager(trophyConfigs, _data, () => Today);
            DailyTasks = new DailyTaskManager(_data, () => Today, SaveGameProgress);
            var todayChallenge = GetDaily(Today);
            if (todayChallenge?.completed == true)
                DailyTasks.RecordCompletion(true, Today);
            CheckAdUnlocks(false);
            if (_hasActiveGame) SudokuTelemetry.SetAdRound(this);
            _cache?.Save();
        }

        public bool OpenLevel(SudokuDifficulty difficulty, int index)
        {
            try
            {
                var candidate = NewSession();
                candidate.BeginLevel(difficulty, index);
                CommitGame(candidate, null, null);
                SetMessage(Session.WasCompleted(difficulty, index) ? "本题已完成过，重玩不会重复累计解锁进度。" : "每行、每列、每个九宫格内，数字 1—9 不重复。");
                return true;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                SetMessage(e.Message); return false;
            }
        }

        public int PeekNextIndex(SudokuDifficulty difficulty) => _data.sudokuPools[(int)difficulty].nextIndex;

        public bool StartNewGame(SudokuDifficulty difficulty, string source = "new_game")
        {
            if (!Session.IsUnlocked(difficulty)) return false;
            int index = PeekNextIndex(difficulty);
            var candidate = NewSession();
            try { candidate.BeginLevel(difficulty, index); }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) { SetMessage(error.Message); return false; }
            CommitGame(candidate, null, null, difficulty, source);
            SetMessage("");
            return true;
        }

        public bool ContinueNormalGame()
        {
            if (!_normalValid) return false;
            if (_normalComplete) return StartNewGame(NormalDifficulty);
            if (!IsDaily && _hasActiveGame) { ReportRoundResume(); return true; }
            var candidate = NewSession();
            if (!candidate.TryRestore(_data.sudokuSaveData)) return false;
            CommitGame(candidate, null, _data.sudokuSaveData);
            SetMessage("");
            return true;
        }

        public SudokuDailySaveData GetDaily(DateTime date)
        {
            _daily.TryGetValue(SudokuDailyRules.DateKey(date.Date), out var record);
            return record;
        }

        public bool CanOpenDaily(DateTime date) => SudokuDailyRules.CanStart(date, Today) && GetDaily(date)?.completed != true;

        public int CompletedDays(DateTime month) => Trophies.CompletedDays(month);

        private void IndexDailyRecords()
        {
            _daily.Clear();
            foreach (var entry in _data.dailyChallenges)
            {
                if (entry == null || !SudokuDailyRules.TryParseDate(entry.date, out _)) continue;
                if (_daily.TryGetValue(entry.date, out var previous) && (previous.completed || !entry.completed)) continue;
                entry.progressPercent = entry.completed ? 100 : Math.Max(0, Math.Min(99, entry.progressPercent));
                _daily[entry.date] = entry;
            }
        }

        public void RefreshDailyCalendar()
        {
            if (Trophies.RefreshAwards())
            {
                _cache?.Save();
                GameEvent.Send(EventDefine.SudokuTrophiesChanged);
            }
        }

        public void ReconcileDailyProgress()
        {
            IndexDailyRecords();
            bool changed = Trophies.RefreshAwards(reconcile: true);
            _cache?.Save();
            if (changed) GameEvent.Send(EventDefine.SudokuTrophiesChanged);
        }

        public bool OpenDailyChallenge(DateTime date)
        {
            date = date.Date;
            if (!CanOpenDaily(date)) return false;
            if (IsDaily && _hasActiveGame && DailyDate == date) { ReportRoundResume(); return true; }
            var record = GetDaily(date);
            var candidate = NewSession();
            if (record != null && candidate.TryRestoreDaily(record.game) &&
                !candidate.IsComplete && !record.game.completionProcessed)
            {
                CommitGame(candidate, record, record.game);
                SetMessage("");
                return true;
            }

            bool recovering = record != null;
            SudokuDifficulty? consumedPool = null;
            try
            {
                if (!recovering || !candidate.TryRestartDaily(record.game))
                {
                    var difficulty = SudokuDailyRules.Difficulty(date);
                    candidate.BeginDailyLevel(difficulty, PeekNextIndex(difficulty));
                    consumedPool = difficulty;
                }
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            {
                SetMessage(error.Message);
                return false;
            }

            record ??= new SudokuDailySaveData { date = SudokuDailyRules.DateKey(date) };
            CommitGame(candidate, record, null, consumedPool);
            SetMessage(recovering ? "挑战存档异常，已重新开始。" : "");
            return true;
        }

        private SudokuSession NewSession()
        {
            var candidate = new SudokuSession(_packs);
            candidate.CopyProgressFrom(Session);
            return candidate;
        }

        private void CommitGame(SudokuSession candidate, SudokuDailySaveData daily, SudokuSaveData saved, SudokuDifficulty? consumedPool = null, string source = "new_game")
        {
            _data.settlement = null;
            CaptureActiveGame();
            // 新普通对局会替换旧普通对局；切换到每日挑战或继续旧题只暂停。
            if (daily == null && saved == null && _normalValid && !_normalComplete && _data.sudokuSaveData.statisticsCounted)
            {
                ReportAbandon(_data.sudokuSaveData, false, null, "replaced");
                Statistics.Abandon((SudokuDifficulty)_data.sudokuSaveData.difficulty);
            }
            Session = candidate; _hasActiveGame = true; IsDaily = daily != null;
            DailyDate = IsDaily ? DateTime.ParseExact(daily.date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : default;
            _data.activeDailyDate = daily?.date;
            if (daily != null && !_daily.ContainsKey(daily.date)) { _daily.Add(daily.date, daily); _data.dailyChallenges.Add(daily); }
            if (consumedPool.HasValue)
                _data.sudokuPools[(int)consumedPool.Value].nextIndex = (candidate.LevelIndex + 1) % candidate.LevelCount(consumedPool.Value);
            LevelRevision++;
            ResetPlayState();
            if (saved != null) RestorePlayState(saved);
            else BeginStatistics();
            SudokuTelemetry.SetAdRound(this);
            SaveGameProgress();
            if (saved == null) ReportRoundStart(IsDaily ? "daily_challenge" : source);
            else ReportRoundResume();
        }

        private void RestorePlayState(SudokuSaveData saved)
        {
            RoundId = saved.roundId ?? (saved.roundId = Guid.NewGuid().ToString("N"));
            ElapsedSeconds = double.IsNaN(saved.elapsedSeconds) || double.IsInfinity(saved.elapsedSeconds) ? 0 : Math.Max(0, Math.Min(315360000, saved.elapsedSeconds));
            SelectedCell = saved.selectedCell >= 0 && saved.selectedCell < 81 ? saved.selectedCell : -1;
            NoteMode = saved.noteMode;
            _statisticsCounted = saved.statisticsCounted; _hadMistake = saved.hadMistake;
            _mistakeCount = Math.Min(MistakeLimit, Math.Max(saved.hadMistake ? 1 : 0, saved.mistakeCount));
            _totalMistakes = Math.Max(_mistakeCount, saved.totalMistakes);
            _hintCount = Math.Max(0, saved.hintCount); _completionProcessed = saved.completionProcessed;
        }

        private void InitializePools()
        {
            var pools = _data.sudokuPools;
            if (pools == null || pools.Length != _packs.Length)
                Array.Resize(ref pools, _packs.Length);

            for (int d = 0; d < _packs.Length; d++)
            {
                var cursor = pools[d];
                if (cursor == null || cursor.packSignature != _packs[d].Signature ||
                    cursor.nextIndex < 0 || cursor.nextIndex >= _packs[d].Count)
                    pools[d] = new SudokuPoolCursor { packSignature = _packs[d].Signature };
            }
            _data.sudokuPools = pools;
        }

        public void NextLevel()
        {
            if (!IsDaily) StartNewGame(Session.Difficulty, "next_round");
        }

        public void PreviousLevel() { if (!IsDaily) OpenLevel(Session.Difficulty, Math.Max(0, Session.LevelIndex - 1)); }

        public void Restart()
        {
            if (!_hasActiveGame || IsDaily && Session.IsComplete) return;
            _data.settlement = null;
            if (!Session.IsComplete)
            {
                if (_statisticsCounted)
                    ReportAbandon(Session.Capture(), IsDaily, IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null, "restart");
                Statistics.Abandon(Session.Difficulty);
            }
            Session.Restart(); LevelRevision++; ResetPlayState(); BeginStatistics();
            SudokuTelemetry.SetAdRound(this);
            SaveGameProgress(); ReportRoundStart("restart"); SetMessage("本题已重开。");
        }

        public bool EnterDigit(int cell, int digit, bool notes)
        {
            if (!CanInteract) return false;
            if (cell < 0 || cell >= 81 || Session.IsGiven(cell)) { SetMessage("请选择一个可填写的空格。"); return false; }
            if (Session.IsLocked(cell)) return false;
            if ((notes && digit != 0) || (digit == 0 && Session.Value(cell) == 0))
            {
                if (!Session.SetDigit(cell, digit, notes)) return false;
                QueueProgressSave();
                Message = digit == 0 ? "" : "笔记模式：再次输入相同数字可取消标记。";
                GameEvent.Send(EventDefine.SudokuCellNotesChanged, cell);
                return true;
            }
            int d = (int)Session.Difficulty;
            bool nextWasLocked = d < 5 && !Session.IsUnlocked((SudokuDifficulty)(d + 1));
            var completedBefore = Session.CompletedRegions(cell);
            if (!Session.SetDigit(cell, digit, notes)) return false;
            if (!notes && digit != 0 && !Session.IsCorrect(cell, digit))
            {
                _hadMistake = true;
                _mistakeCount++;
                _totalMistakes++;
            }
            CompleteGame();
            var newlyCompleted = Session.CompletedRegions(cell) & ~completedBefore;
            if (Session.IsComplete || IsAwaitingRevive) SaveGameProgress();
            else QueueProgressSave();
            if (Session.IsComplete && !IsDaily)
            {
                string message = "通关！当前难度已完成 " + Session.CompletedCount(Session.Difficulty) + " 道不同题。";
                if (nextWasLocked && Session.IsUnlocked((SudokuDifficulty)(d + 1))) message += "\n已解锁「" + SudokuBoard.DifficultyNames[d + 1] + "」！";
                SetMessage(message);
            }
            else SetMessage(Session.HasConflict(cell) ? "红色数字与同行、同列或同宫数字重复。" : "");
            NotifyRegionsCompleted(cell, newlyCompleted);
            return true;
        }

        // Call only after revival succeeds. The revision rejects callbacks from an older round.
        public bool TryRevive(int expectedRevision)
        {
            if (expectedRevision != LevelRevision || !IsAwaitingRevive) return false;
            _mistakeCount--;
            SaveGameProgress();
            SetMessage("");
            return true;
        }

        private void ResetPlayState()
        {
            RoundId = Guid.NewGuid().ToString("N");
            ElapsedSeconds = 0; SelectedCell = -1; NoteMode = false; IsPaused = false;
            _statisticsCounted = _hadMistake = false;
            _mistakeCount = _totalMistakes = _hintCount = 0; _completionProcessed = false;
        }
        public void SelectCell(int index)
        {
            if (!CanInteract || index < 0 || index >= 81) return;
            if (SelectedCell == index) return;
            SelectedCell = index;
            GameEvent.Send(EventDefine.SudokuSelectionChanged);
        }
        public void ToggleNotes()
        {
            if (!CanInteract) return;
            NoteMode = !NoteMode;
            QueueProgressSave();
            GameEvent.Send(EventDefine.SudokuNoteModeChanged);
        }
        public void Undo()
        {
            if (!CanInteract || !Session.Undo()) return;
            QueueProgressSave(); SetMessage("");
        }
        public void TogglePause()
        {
            if (!IsWindowActive || IsAdShowing || Session.IsComplete || IsAwaitingRevive) return;
            IsPaused = !IsPaused; SaveGameProgress(); GameEvent.Send(EventDefine.SudokuStateChanged);
        }
        public void SetSuspended(bool suspended)
        {
            if (IsSuspended == suspended) return;
            if (suspended) GameSDK.AdTelemetry.BannerHidden("background");
            IsSuspended = suspended;
            if (suspended) SaveGameProgress();
            GameEvent.Send(EventDefine.SudokuStateChanged);
        }
        public void SetWindowActive(bool active)
        {
            if (IsWindowActive == active) return;
            IsWindowActive = active;
            if (!active) SaveGameProgress();
        }
        public void SetAdShowing(bool showing)
        {
            IsAdShowing = showing;
            if (showing) SaveGameProgress();
            GameEvent.Send(EventDefine.SudokuStateChanged);
        }
        public void Tick(float seconds)
        {
            if (CanInteract && !GameSDK.SDK.IsInterstitialShowing && seconds > 0 && !float.IsNaN(seconds) && !float.IsInfinity(seconds))
            {
                ElapsedSeconds += seconds;
                _unsavedPlayTime += seconds;
                if (_statisticsCounted) Statistics.AddTime(Session.Difficulty, seconds);
            }
        }
        public bool CanFillAllNotes => CanInteract && Session.CanFillAllNotes;

        public bool TryFillAllNotes(bool adRewarded, int expectedRevision)
        {
            if (!adRewarded || expectedRevision != LevelRevision || !CanInteract || !Session.FillAllNotes()) return false;
            SaveGameProgress();
            SetMessage("");
            return true;
        }

        public bool TryUseHint(bool adRewarded, int expectedRevision)
        {
            if (!CanInteract || expectedRevision != LevelRevision) return false;
            int cell = Session.FindHintCell(SelectedCell);
            if (cell < 0) return false;
            bool byCount = Props.tipCount > 0;
            bool byCoin = !byCount && Props.coinCount >= HintCoinCost;
            if (!byCount && !byCoin && !adRewarded) return false;
            var completedBefore = Session.CompletedRegions(cell);
            if (!Session.ApplyHint(cell)) return false;
            _hintCount++;
            var bi = GameSDK.BiManager.SudokuHintUsed;
            bi.SetData(RoundId, (int)Session.Difficulty, Session.LevelIndex + 1, IsDaily ? "daily" : "normal",
                IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null,
                byCount ? "inventory" : byCoin ? "coins" : "rewarded_ad",
                !byCount && !byCoin ? AdSystem.LastRewardRequestId(AdIds.Tip) : null);
            bi.Report();
            CompleteGame();
            var newlyCompleted = Session.CompletedRegions(cell) & ~completedBefore;
            if (byCount) Props.tipCount--;
            else if (byCoin) Props.coinCount -= HintCoinCost;
            SelectedCell = cell;
            SaveGameProgress();
            SetMessage(Session.IsComplete ? "通关！" : "已填入一个正确数字。");
            NotifyRegionsCompleted(cell, newlyCompleted);
            return true;
        }
        private void BeginStatistics()
        {
            _statisticsCounted = true; _hadMistake = false;
            Statistics.Begin(Session.Difficulty);
        }

        private void CompleteGame()
        {
            // 玩家操作或 GM 使本局首次完成时结算；存档和读档不会重复结算。
            if (!Session.IsComplete || _completionProcessed) return;
            _completionProcessed = true;
            if (!_statisticsCounted)
            {
                _statisticsCounted = true;
                Statistics.Begin(Session.Difficulty);
                Statistics.AddTime(Session.Difficulty, ElapsedSeconds);
            }
            Statistics.Complete(Session.Difficulty, ElapsedSeconds, !_hadMistake);
            DailyTasks.RecordCompletion(IsDaily, DailyDate);
            var rule = _scoring[(int)Session.Difficulty];
            int score = rule.Calculate(ElapsedSeconds, _totalMistakes, _hintCount);
            var stats = Statistics.Get(Session.Difficulty);
            bool newRecord = score > stats.bestScore;
            if (newRecord) stats.bestScore = score;
            _data.settlement = new SudokuSettlementData
            {
                id = Guid.NewGuid().ToString("N"), roundId = RoundId, difficulty = (int)Session.Difficulty,
                score = score, bestScore = stats.bestScore, seconds = ElapsedSeconds,
                bestSeconds = stats.won > 0 ? stats.bestSeconds : ElapsedSeconds,
                mistakes = _totalMistakes, hints = _hintCount, daily = IsDaily, newRecord = newRecord,
                dailyDate = IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null,
                coins = rule.Coins, tips = rule.Tips
            };
            SettlementProgressBefore = SettlementProgress;
            // 宝箱满额后保留原奖励，领取前不进入下一轮累计。
            if (!CanClaimSettlementReward)
            {
                _data.settlementProgress++;
                if (_data.settlementProgress == SettlementRequiredWins)
                    _data.settlementReward = Settlement;
            }
            ReportRoundComplete();
            CheckAdUnlocks(true);
        }

        public bool TryClaimSettlement(SudokuSettlementData result, bool doubled, string claimMethod = "auto")
        {
            if (!CanClaimSettlementReward || !ReferenceEquals(result, SettlementReward)) return false;
            int multiplier = doubled ? 2 : 1;
            int previousCoins = Props.coinCount, previousHints = Props.tipCount;
            Props.coinCount = (int)Math.Min(int.MaxValue, (long)Props.coinCount + Math.Max(0, result.coins) * (long)multiplier);
            Props.tipCount = (int)Math.Min(int.MaxValue, (long)Props.tipCount + Math.Max(0, result.tips) * (long)multiplier);
            result.claimedMultiplier = multiplier;
            _data.settlementReward = null;
            _data.settlementProgress = 0;
            SaveGameProgress();
            GameSDK.BiManager.RewardClaimed.SetData("settlement", doubled ? "rewarded_ad" : claimMethod, multiplier,
                Props.coinCount - previousCoins, Props.tipCount - previousHints, result.roundId,
                doubled ? AdSystem.LastRewardRequestId(AdIds.Settlement) : null).Report();
            GameEvent.Send(EventDefine.SudokuStateChanged);
            return true;
        }

        private void NotifyRegionsCompleted(int cell, SudokuCompletedRegion regions)
        {
            // 先完成状态刷新，再播放；读档、选格和笔记不会重播已完成区域。
            if (regions != SudokuCompletedRegion.None)
                GameEvent.Send(EventDefine.SudokuRegionsCompleted, this, cell, regions);
        }
        private float _saveDelay, _unsavedPlayTime;

        private void QueueProgressSave()
        {
            // 从首次改动开始计时，连续输入也不会无限推迟保存。
            if (_saveDelay <= 0) _saveDelay = 0.5f;
        }

        internal void UpdatePendingSave(float seconds)
        {
            if (_saveDelay > 0)
            {
                _saveDelay -= seconds;
                if (_saveDelay <= 0) SaveGameProgress();
            }
            else if (_unsavedPlayTime >= 30f) SaveGameProgress();
        }

        public void SaveGameProgress()
        {
            _saveDelay = _unsavedPlayTime = 0;
            bool dailyWin = IsDaily && _hasActiveGame && Session.IsComplete && !GetDaily(DailyDate).completed;
            CaptureActiveGame();
            bool trophiesChanged = dailyWin ? Trophies.RefreshAwards(DailyDate, RoundId) : Trophies.RefreshAwards();
            _cache?.Save();
            if (trophiesChanged) GameEvent.Send(EventDefine.SudokuTrophiesChanged);
        }

        internal void CaptureActiveGame()
        {
            if (!_hasActiveGame) return;
            var data = Session.Capture();
            data.roundId = RoundId; data.progressPercent = Session.ProgressPercent;
            data.elapsedSeconds = ElapsedSeconds; data.selectedCell = SelectedCell; data.noteMode = NoteMode;
            data.statisticsCounted = _statisticsCounted; data.hadMistake = _hadMistake;
            data.mistakeCount = _mistakeCount;
            data.totalMistakes = _totalMistakes;
            data.hintCount = _hintCount; data.completionProcessed = _completionProcessed;
            if (IsDaily)
            {
                var record = _daily[SudokuDailyRules.DateKey(DailyDate)];
                record.game = data;
                record.completed |= Session.IsComplete;
                record.progressPercent = data.progressPercent;
            }
            else
            {
                _data.sudokuSaveData = data; _normalValid = true; _normalComplete = Session.IsComplete;
            }
        }

        private void ReportRoundStart(string source)
        {
            GameSDK.BiManager.SudokuRoundStart.SetData(RoundId, (int)Session.Difficulty, Session.LevelIndex + 1, IsDaily ? "daily" : "normal",
                IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null,
                SudokuTelemetry.Milliseconds(ElapsedSeconds), Session.ProgressPercent, _mistakeCount, _hintCount, source).Report();
        }

        private void ReportRoundResume()
        {
            GameSDK.BiManager.SudokuRoundResume.SetData(RoundId, (int)Session.Difficulty, Session.LevelIndex + 1, IsDaily ? "daily" : "normal",
                IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null,
                SudokuTelemetry.Milliseconds(ElapsedSeconds), Session.ProgressPercent, _mistakeCount, _hintCount).Report();
        }

        private void ReportRoundComplete()
        {
            GameSDK.BiManager.SudokuRoundComplete.SetData(RoundId, (int)Session.Difficulty, Session.LevelIndex + 1, IsDaily ? "daily" : "normal",
                IsDaily ? SudokuDailyRules.DateKey(DailyDate) : null,
                SudokuTelemetry.Milliseconds(ElapsedSeconds), Session.ProgressPercent, Settlement.mistakes, _hintCount, Settlement.score, _hadMistake ? 0 : 1, Statistics.Get(Session.Difficulty).currentStreak).Report();
        }

        private void ReportAbandon(SudokuSaveData saved, bool daily, string date, string reason)
        {
            bool active = daily || !IsDaily;
            if (active ? !_statisticsCounted : !saved.statisticsCounted) return;
            string id = active ? RoundId : saved.roundId;
            if (string.IsNullOrEmpty(id)) id = saved.roundId = Guid.NewGuid().ToString("N");
            var bi = GameSDK.BiManager.SudokuRoundAbandon;
            bi.SetData(id, saved.difficulty, saved.puzzleIndex + 1, daily ? "daily" : "normal", daily ? date : null,
                SudokuTelemetry.Milliseconds(active ? ElapsedSeconds : saved.elapsedSeconds),
                active ? Session.ProgressPercent : saved.progressPercent,
                active ? _mistakeCount : saved.mistakeCount, active ? _hintCount : saved.hintCount, reason);
            bi.Report();
        }

        private void CheckAdUnlocks(bool fromRound)
        {
            int normal = 0, wins = 0;
            for (int i = 0; i < 6; i++)
            {
                normal += Session.CompletedCount((SudokuDifficulty)i);
                wins += Statistics.Get((SudokuDifficulty)i).won;
            }
            ReportAdUnlock(1, "banner", AdIds.BannerUnlockWins, normal, normal, fromRound);
            ReportAdUnlock(2, "interstitial", AdIds.InterstitialUnlockWins, wins, normal, fromRound);
        }

        private void ReportAdUnlock(int flag, string feature, int threshold, int wins, int normal, bool fromRound)
        {
            if ((_data.telemetryAdUnlockFlags & flag) != 0 || wins < threshold) return;
            _data.telemetryAdUnlockFlags |= flag;
            var bi = GameSDK.BiManager.AdFeatureUnlocked;
            bi.SetData(feature, threshold, normal, wins, fromRound ? RoundId : null);
            bi.Report();
        }

        public void SetMessage(string message)
        {
            Message = message;
            GameEvent.Send(EventDefine.SudokuStateChanged);
        }

        public string DescribeState()
        {
            var text = new StringBuilder();
            text.Append(SudokuBoard.DifficultyNames[(int)Session.Difficulty]).Append(" 第 ").Append(Session.LevelIndex + 1).Append('/').Append(Session.LevelCount(Session.Difficulty)).Append(" 关");
            text.Append(Session.IsComplete ? "，已通关" : "，进行中");
            for (int d = 0; d < 6; d++) text.Append("\n").Append(SudokuBoard.DifficultyNames[d]).Append(Session.IsUnlocked((SudokuDifficulty)d) ? "：已解锁，完成 " : "：未解锁，完成 ").Append(Session.CompletedCount((SudokuDifficulty)d)).Append(" 题");
            return text.ToString();
        }

#if !TE_RELEASE
        public void DebugGrantTrophy(int yearMonth)
        {
            Trophies.DebugGrant(yearMonth);
            SaveDebugTrophyChange($"{yearMonth} 奖杯已获得。");
        }

        public void DebugSetTrophyProgress(int yearMonth, int completedDays)
        {
            Trophies.DebugSetProgress(yearMonth, completedDays);
            SaveDebugTrophyChange($"{yearMonth} 奖杯进度已设为 {completedDays} 天。");
        }

        public void DebugClearTrophies(int? yearMonth)
        {
            Trophies.DebugClear(yearMonth);
            SaveDebugTrophyChange(yearMonth.HasValue ? $"{yearMonth} 奖杯和进度已清除。" : "全部奖杯和进度已清除。");
        }

        private void SaveDebugTrophyChange(string message)
        {
            _cache?.Save();
            GameEvent.Send(EventDefine.SudokuTrophiesChanged);
            SetMessage("[GM] " + message);
        }

        public void DebugUnlockAll()
        {
            Session.DebugUnlockAll(); SetMessage("[GM] 已临时解锁全部难度，实际通关数不变。");
        }
        public void DebugResetProgress()
        {
            Session = new SudokuSession(_packs); Session.BeginLevel(SudokuDifficulty.Quick, 0);
            _hasActiveGame = _normalValid = true; _normalComplete = IsDaily = false;
            DailyDate = default; _data.activeDailyDate = null;
            _data.settlement = _data.settlementReward = null;
            _data.settlementProgress = 0;
            _data.dailyChallenges.Clear();
            _daily.Clear();
            _data.sudokuPools = null;
            InitializePools();
            Trophies.ClearAwards(); Statistics.Clear();
            _data.sudokuPools[0].nextIndex = 1 % _packs[0].Count;
            LevelRevision++; ResetPlayState(); SaveGameProgress(); SetMessage("[GM] 数独进度已重置，仅快速档开放。");
        }
        public void DebugComplete()
        {
            EnsureDebugRound(); Session.DebugComplete(); CompleteGame();
            SaveGameProgress(); SetMessage("[GM] 本关已通关，解锁进度按不同题累计。");
        }
        public void DebugFillNext()
        {
            EnsureDebugRound(); bool filled = Session.DebugFillNext(); CompleteGame(); SaveGameProgress();
            SetMessage(filled ? "[GM] 已填入一个正确数字。" : "[GM] 本关已完成。");
        }
        private void EnsureDebugRound()
        {
            if (!_hasActiveGame) StartNewGame(Session.Difficulty);
            if (Session.IsComplete || _statisticsCounted) return;
            _statisticsCounted = true;
            Statistics.Begin(Session.Difficulty);
            Statistics.AddTime(Session.Difficulty, ElapsedSeconds);
            ReportRoundStart("new_game");
        }
        public void DebugSetProps(int hints, int coins)
        {
            Props.tipCount = Math.Max(0, hints); Props.coinCount = Math.Max(0, coins);
            SaveGameProgress(); SetMessage("[GM] 已更新提示数量和金币。");
        }
#endif
    }
}
