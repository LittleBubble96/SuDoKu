using System;
using Cysharp.Threading.Tasks;
using TEngine;
using UnityEngine;
using GameLogic.Data;

namespace GameLogic.Sudoku
{
    public static class SudokuPresenter
    {
        public static SudokuGameController Current { get; private set; }
        public static GameCacheManager Cache { get; private set; }
        private static GameObject _bridge;
        private static bool _openingPalette, _openingDailySignIn, _openingDailyTask;
        public static CoinViewManager Coins { get; private set; }
        public static DailySignInManager DailySignIn { get; private set; }
        public static bool IsNavigating { get; private set; }

        public static async UniTask LaunchAsync()
        {
            GameSDK.SDK.PreloadInterstitial(AdIds.Interstitial);
            var token = GameModule.Base.GetCancellationTokenOnDestroy();
            var tasks = new UniTask<SudokuPack>[6];
            for (int d = 0; d < 6; d++) tasks[d] = LoadPackAsync((SudokuDifficulty)d, token);
            var packs = await UniTask.WhenAll(tasks);
            Cache = new GameCacheManager();
            await Cache.LoadAsync();
            await ConfigSystem.Instance.Tables.TbLanguageAsync();
            await ConfigSystem.Instance.Tables.TbTrophyAsync();
            await ConfigSystem.Instance.Tables.TbSettlementAsync();
            Current = new SudokuGameController(packs, Cache, trophyConfigs: ConfigSystem.Instance.Tables.TbTrophy.DataList,
                settlementConfigs: ConfigSystem.Instance.Tables.TbSettlement.DataList);
            Coins = new CoinViewManager(Current.Props);
            var signInGame = Current;
            DailySignIn = new DailySignInManager(Cache, () => signInGame.Today);
            SudokuThemeManager.Initialize(Cache, Current.SaveGameProgress);
            SudokuSettingsManager.Initialize(Cache, Current.SaveGameProgress);
            _bridge = new GameObject("[SudokuAppBridge]");
            UnityEngine.Object.DontDestroyOnLoad(_bridge);
            _bridge.AddComponent<SudokuAppBridge>();
            Current.SetWindowActive(false);
            var home = await GameModule.UI.ShowUIAsyncAwait<UIHome>();
            if (home == null) throw new InvalidOperationException("首页加载失败。");
            await home.WaitForContentAsync(token);
#if !TE_RELEASE
            await GMSingle.Instance.InitializeAsync(Current);
#endif
        }

        public static async UniTask ShowHomeAsync(bool selectHomeTab = false)
        {
            if (IsNavigating || Current == null || Current.IsAdShowing) return;
            var game = Current;
            var token = GameModule.Base.GetCancellationTokenOnDestroy();
            bool wasActive = game.IsWindowActive;
            IsNavigating = true;
            using (UIInteractionLock.Acquire())
            {
                game.SetWindowActive(false);
                try
                {
                    var home = await GameModule.UI.ShowUIAsyncAwait<UIHome>();
                    if (home == null) throw new InvalidOperationException("首页加载失败。");
                    if (game.IsDaily && !selectHomeTab) home.SelectDailyDate(game.DailyDate);
                    else home.SelectTab(0);
                    await home.WaitForContentAsync(token);
                    token.ThrowIfCancellationRequested();
                    GameModule.UI.CloseUI<UIScoreInfo>();
                    GameModule.UI.CloseUI<UIReward>();
                    GameModule.UI.CloseUI<UISettlement>();
                    game.TryClaimSettlement(game.Settlement, false);
                    Coins?.RefreshView();
                    GameModule.UI.CloseUI<UISudoku>();
                }
                catch
                {
                    if (!token.IsCancellationRequested)
                    {
                        GameModule.UI.CloseUI<UIHome>();
                        game.SetWindowActive(wasActive);
                    }
                    throw;
                }
                finally { IsNavigating = false; }
            }
        }

        public static async UniTask ShowPaletteAsync(UIWindow owner)
        {
            if (_openingPalette || IsNavigating || Current.IsAdShowing || !owner.IsOpen) return;
            _openingPalette = true;
            int version = owner.OpenVersion;
            Current.SaveGameProgress();
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    var existing = await GameModule.UI.GetUIAsyncAwait<UIPalette>();
                    if (existing != null && existing.IsOpen) return;
                    await GameModule.UI.ShowUIAsyncAwait<UIPalette>(owner);
                    if (!owner.IsOpen || owner.OpenVersion != version) GameModule.UI.CloseUI<UIPalette>();
                }
                catch (OperationCanceledException) { }
                finally { _openingPalette = false; }
            }
        }

        public static async UniTask ShowDailySignInAsync(UIWindow owner)
        {
            if (_openingDailySignIn || IsNavigating || Current.IsAdShowing || !owner.IsOpen) return;
            _openingDailySignIn = true;
            int version = owner.OpenVersion;
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    var existing = await GameModule.UI.GetUIAsyncAwait<UIDailySignIn>();
                    if (existing != null && existing.IsOpen) return;
                    await GameModule.UI.ShowUIAsyncAwait<UIDailySignIn>();
                    if (!owner.IsOpen || owner.OpenVersion != version) GameModule.UI.CloseUI<UIDailySignIn>();
                }
                catch (OperationCanceledException) { }
                finally { _openingDailySignIn = false; }
            }
        }

        public static async UniTask ShowDailyTaskAsync(UIWindow owner)
        {
            if (_openingDailyTask || IsNavigating || Current.IsAdShowing || !owner.IsOpen) return;
            _openingDailyTask = true;
            int version = owner.OpenVersion;
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    var existing = await GameModule.UI.GetUIAsyncAwait<UIDailyTask>();
                    if (existing != null && existing.IsOpen) return;
                    await GameModule.UI.ShowUIAsyncAwait<UIDailyTask>();
                    if (!owner.IsOpen || owner.OpenVersion != version) GameModule.UI.CloseUI<UIDailyTask>();
                }
                catch (OperationCanceledException) { }
                finally { _openingDailyTask = false; }
            }
        }

        public static UniTask ContinueGameAsync() => OpenGameAsync(null, null);
        public static UniTask StartNewGameAsync(SudokuDifficulty difficulty, string source = "new_game") => OpenGameAsync(difficulty, null, source);
        public static UniTask StartDailyChallengeAsync(DateTime date) => OpenGameAsync(null, date.Date);

        private static async UniTask OpenGameAsync(SudokuDifficulty? difficulty, DateTime? dailyDate, string source = "new_game")
        {
            if (IsNavigating || Current == null || Current.IsAdShowing) return;
            var game = Current;
            if (dailyDate.HasValue)
            {
                if (!game.CanOpenDaily(dailyDate.Value)) return;
            }
            else if (difficulty.HasValue)
            {
                if (!game.Session.IsUnlocked(difficulty.Value)) return;
            }
            else if (!game.HasNormalGame) return;
            var token = GameModule.Base.GetCancellationTokenOnDestroy();
            UISudoku window;
            UIGuide guide = null;
            int windowVersion, levelRevision;
            IsNavigating = true;
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    var home = await GameModule.UI.GetUIAsyncAwait<UIHome>(token);
                    int homeVersion = home?.OpenVersion ?? 0;
                    window = await GameModule.UI.ShowUIAsyncAwait<UISudoku>(new SudokuContext(game));
                    token.ThrowIfCancellationRequested();
                    if (window == null) throw new InvalidOperationException("数独界面加载失败。");
                    if (home != null && (!home.IsOpen || home.OpenVersion != homeVersion))
                    {
                        GameModule.UI.CloseUI<UISudoku>();
                        return;
                    }
                    await UniTask.WaitUntil(() => window.IsBoardReady, cancellationToken: token);
                    // 资源和棋盘准备成功后才替换旧对局；加载失败不会丢失旧题。
                    bool opened = dailyDate.HasValue ? game.OpenDailyChallenge(dailyDate.Value) :
                        difficulty.HasValue ? game.StartNewGame(difficulty.Value, source) : game.ContinueNormalGame();
                    if (!opened)
                    {
                        GameModule.UI.CloseUI<UISudoku>();
                        return;
                    }
                    var popup = await GameModule.UI.GetUIAsyncAwait<UIHomeNewGame>(token);
                    if (popup != null && popup.IsOpen)
                    {
                        GameModule.UI.HideUI<UIHomeNewGame>();
                        await UniTask.WaitUntil(() => !popup.IsOpen, cancellationToken: token);
                    }
                    GameModule.UI.CloseUI<UIHome>();
                    GameModule.UI.CloseUI<UIScoreInfo>();
                    GameModule.UI.CloseUI<UIReward>();
                    GameModule.UI.CloseUI<UISettlement>();
                    Coins?.RefreshView();
                    windowVersion = window.OpenVersion;
                    levelRevision = game.LevelRevision;
                    if (!Cache.CacheData.hasShownInGameGuide)
                        guide = await ShowFirstInGameGuideAsync(token);
                }
                catch
                {
                    if (!token.IsCancellationRequested) GameModule.UI.CloseUI<UISudoku>();
                    throw;
                }
                finally { IsNavigating = false; }
            }

            // Let the guide receive input after the navigation lock is released.
            if (guide != null)
                await UniTask.WaitUntil(() => !guide.Visible || !window.IsOpen || window.OpenVersion != windowVersion,
                    cancellationToken: token);

            if (!window.IsOpen || window.OpenVersion != windowVersion || game.LevelRevision != levelRevision) return;
            game.SetWindowActive(true);
            if (game.IsPaused) game.TogglePause();
            TryShowEntryInterstitial(game);
            GameEvent.Send(EventDefine.SudokuStateChanged);
        }

        private static void TryShowEntryInterstitial(SudokuGameController game)
        {
            if (string.IsNullOrWhiteSpace(AdIds.Interstitial)) return;
            int wins = 0;
            for (int difficulty = 0; difficulty < 6; difficulty++)
                wins += game.Statistics.Get((SudokuDifficulty)difficulty).won;
            if (wins < AdIds.InterstitialUnlockWins) return;

            game.SetAdShowing(true);
            if (!GameSDK.SDK.TryShowInterstitial(() => game.SetAdShowing(false)))
                game.SetAdShowing(false);
        }

        private static async UniTask<UIGuide> ShowFirstInGameGuideAsync(System.Threading.CancellationToken token)
        {
            UIGuide guide;
            try
            {
                guide = await GameModule.UI.ShowUIAsyncAwait<UIGuide>("first_game");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception error) when (!(error is OperationCanceledException))
            {
                Debug.LogException(error);
                return null;
            }

            token.ThrowIfCancellationRequested();
            if (guide?.Visible != true) return null;
            Cache.CacheData.hasShownInGameGuide = true;
            Cache.Save();
            return guide;
        }

        public static void SaveOnQuit()
        {
            Current?.SaveGameProgress();
            Cache?.FlushOnQuit();
        }
        public static void Release()
        {
            SaveOnQuit();
            AdSystem.Dispose();
            GameSDK.AdTelemetry.SetRound(null);
            Coins?.Dispose(); Coins = null;
            SudokuThemeManager.Release();
            SudokuSettingsManager.Release();
            if (_bridge != null) UnityEngine.Object.Destroy(_bridge);
            _bridge = null; Current = null; Cache = null; DailySignIn = null; IsNavigating = false; _openingPalette = _openingDailySignIn = _openingDailyTask = false;
            GameSDK.SDK.DestroyInterstitial();
        }
        public static void SetAudioVolumes(float music, float sound)
        {
            SudokuSettingsManager.SetAudioVolumes(music, sound);
        }

        private static async UniTask<SudokuPack> LoadPackAsync(SudokuDifficulty difficulty, System.Threading.CancellationToken token)
        {
            string location = "sudoku_" + difficulty.ToString().ToLowerInvariant();
            TextAsset asset = null;
            try
            {
                asset = await GameModule.Resource.LoadAssetAsync<TextAsset>(location, token);
                if (asset == null) throw new InvalidOperationException("无法加载关卡包: " + location);
                var pack = SudokuPack.Read(asset.bytes);
                if (pack.Difficulty != difficulty) throw new InvalidOperationException("关卡包难度不匹配: " + location);
                return pack;
            }
            finally { if (asset != null) GameModule.Resource.UnloadAsset(asset); }
        }
    }

    public sealed class SudokuContext
    {
        public readonly SudokuGameController Game;
        public SudokuContext(SudokuGameController game) { Game = game; }
    }
}
