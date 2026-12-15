using System;
using System.Collections.Generic;
using GameConfig.settlement;

namespace GameLogic.Sudoku
{
    public sealed class SudokuScoringRules
    {
        public readonly int BaseScore, ReferenceSeconds, FullScoreSeconds, SpeedPercent, MistakePercent, HintPercent, Coins, Tips;

        public SudokuScoringRules(int baseScore, int referenceSeconds, int speedPercent = 50,
            int mistakePercent = 5, int hintPercent = 10, int coins = 100, int tips = 1, int fullScoreSeconds = 0)
        {
            if (baseScore <= 0 || fullScoreSeconds < 0 || fullScoreSeconds >= referenceSeconds || speedPercent < 0 || speedPercent > 100 ||
                mistakePercent < 0 || mistakePercent > 100 || hintPercent < 0 || hintPercent > 100 || coins < 0 || tips < 0)
                throw new ArgumentException("结算配置的分数、用时、百分比或奖励无效。");
            FullScoreSeconds = fullScoreSeconds;
            BaseScore = baseScore; ReferenceSeconds = referenceSeconds; SpeedPercent = speedPercent;
            MistakePercent = mistakePercent; HintPercent = hintPercent; Coins = coins; Tips = tips;
        }

        public int MaxBonus => (int)((long)BaseScore * SpeedPercent / 100);
        public int MaxScore => BaseScore + MaxBonus;
        public int MistakeCost => (int)((long)BaseScore * MistakePercent / 100);
        public int HintCost => (int)((long)BaseScore * HintPercent / 100);

        public int SpeedBonus(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds >= ReferenceSeconds) return 0;
            // 与界面计时一致，按已过的整秒计算。
            int elapsed = (int)Math.Floor(Math.Max(0, seconds));
            if (elapsed <= FullScoreSeconds) return MaxBonus;
            return (int)((long)MaxBonus * (ReferenceSeconds - elapsed) / (ReferenceSeconds - FullScoreSeconds));
        }

        public int Calculate(double seconds, int mistakes, int hints)
        {
            long penalty = (long)Math.Max(0, mistakes) * MistakeCost + (long)Math.Max(0, hints) * HintCost;
            return (int)Math.Max(0, BaseScore + SpeedBonus(seconds) - penalty);
        }

        internal static SudokuScoringRules[] Load(IEnumerable<ConfSettlement> configs)
        {
            // 无配置参数供离线规则验证及既有构造调用使用。正式入口总是传入 Luban 配置。
            if (configs == null) return new[] { new SudokuScoringRules(100, 180, fullScoreSeconds: 30), new SudokuScoringRules(200, 300, fullScoreSeconds: 60),
                new SudokuScoringRules(400, 600, fullScoreSeconds: 120), new SudokuScoringRules(600, 900, fullScoreSeconds: 180),
                new SudokuScoringRules(800, 1200, fullScoreSeconds: 300), new SudokuScoringRules(1000, 1800, fullScoreSeconds: 480) };
            var result = new SudokuScoringRules[6];
            foreach (var c in configs)
            {
                if (c.Id < 0 || c.Id >= 6 || result[c.Id] != null) throw new ArgumentException("结算配置难度重复或越界。");
                result[c.Id] = new SudokuScoringRules(c.BaseScore, c.ReferenceSeconds, c.SpeedPercent,
                    c.MistakePercent, c.HintPercent, c.Coins, c.Tips, c.FullScoreSeconds);
            }
            for (int i = 0; i < result.Length; i++) if (result[i] == null) throw new ArgumentException("结算配置必须包含六档难度。");
            return result;
        }
    }
}
