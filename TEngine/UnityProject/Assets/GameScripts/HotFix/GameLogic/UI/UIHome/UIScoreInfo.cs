using GameLogic.Localization;
using GameLogic.Sudoku;
using TEngine;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static GameLogic.Localization.LocalizationHelper;

namespace GameLogic
{
    [Window(UILayer.Top, "UIScoreInfo")]
    public sealed class UIScoreInfo : UIWindow
    {
        private const string Dialog = "SafeRoot/m_dialogRoot/";
        private static readonly string[] Rows = { "BaseRoot", "BonusRoot", "MistakeRoot", "HintRoot" };
        private readonly TMP_Text[] _labels = new TMP_Text[Rows.Length];
        private readonly TMP_Text[] _values = new TMP_Text[Rows.Length];
        private TMP_Text _title, _difficulty, _totalLabel, _totalValue, _rules, _confirm;
        private RectTransform _totalRoot, _rulesRoot;
        private UIPopupAnimation _animation;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _animation = new UIPopupAnimation(gameObject.GetComponent<CanvasGroup>(),
                FindChildComponent<RectTransform>("SafeRoot/m_dialogRoot"));
            CreateWidget<XYButton>("m_maskBtn").OnAddListener(Dismiss);
            CreateWidget<XYButton>(Dialog + "HeaderRoot/m_closeBtn").OnAddListener(Dismiss);
            CreateWidget<XYButton>(Dialog + "ActionRoot/m_confirmBtn").OnAddListener(Dismiss);
            BindImage("m_background", SudokuThemeRole.Surface);
            BindImage("HeaderRoot/m_closeBtn/m_icon", SudokuThemeRole.MutedText);
            BindImage("ActionRoot/m_confirmBtn/m_background", SudokuThemeRole.Accent);
            BindImage("m_divider", SudokuThemeRole.Line);

            _title = Label("HeaderRoot/m_title");
            _difficulty = Label("HeaderRoot/m_difficulty", SudokuThemeRole.Accent);
            for (int i = 0; i < Rows.Length; i++)
            {
                string row = "BreakdownRoot/" + Rows[i];
                _labels[i] = Label(row + "/m_label");
                _values[i] = Label(row + "/m_value");
            }
            _totalRoot = FindChildComponent<RectTransform>(Dialog + "m_totalRoot");
            _totalLabel = Label("m_totalRoot/m_label");
            _totalValue = Label("m_totalRoot/m_value");
            _rulesRoot = FindChildComponent<RectTransform>(Dialog + "m_rulesRoot");
            _rules = Label("m_rulesRoot/m_rules", SudokuThemeRole.MutedText);
            _confirm = Label("ActionRoot/m_confirmBtn/m_label", SudokuThemeRole.Surface);
        }

        private TMP_Text Label(string path, SudokuThemeRole role = SudokuThemeRole.Text)
        {
            var text = FindChildComponent<TMP_Text>(Dialog + path);
            UIThemeColor.Bind(text, role);
            return text;
        }

        private void BindImage(string path, SudokuThemeRole role) =>
            UIThemeColor.Bind(FindChildComponent<Image>(Dialog + path), role);

        private static void Dismiss() => GameModule.UI.CloseUI<UIScoreInfo>();

        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent(LocalizationModule.Event_LanguageChanged, RefreshDisplay);
        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            if (!IsOpen) return;
            var context = UserData as SettlementContext;
            var result = context?.Result;
            bool details = result != null;
            var difficulty = details ? (SudokuDifficulty)result.difficulty : (SudokuDifficulty)UserData;
            var rule = (context?.Game ?? SudokuPresenter.Current).Scoring(difficulty);
            _title.text = GetLocalText(details ? LanguageKey.score_details : LanguageKey.score_rules);
            _difficulty.text = string.Format(GetLocalText(LanguageKey.score_max),
                SudokuUIFormatting.Difficulty(difficulty), rule.MaxScore);
            _confirm.text = GetLocalText(LanguageKey.help_got_it);
            _labels[0].text = GetLocalText(LanguageKey.score_base);
            _labels[1].text = GetLocalText(LanguageKey.score_bonus);
            _totalRoot.gameObject.SetActive(details);
            _rulesRoot.anchorMax = new Vector2(.932f, details ? .36f : .46f);
            UIThemeColor.Bind(_values[1], details ? SudokuThemeRole.Accent : SudokuThemeRole.Text);
            for (int i = 2; i < Rows.Length; i++)
                UIThemeColor.Bind(_values[i], details ? SudokuThemeRole.Error : SudokuThemeRole.Text);

            string timeRule = string.Format(GetLocalText(LanguageKey.score_speed_rule),
                SudokuUIFormatting.Time(rule.FullScoreSeconds), rule.MaxBonus, SudokuUIFormatting.Time(rule.ReferenceSeconds));
            if (details)
            {
                _labels[2].text = string.Format(GetLocalText(LanguageKey.score_mistakes), result.mistakes);
                _labels[3].text = string.Format(GetLocalText(LanguageKey.score_hints), result.hints);
                _values[0].text = rule.BaseScore.ToString();
                _values[1].text = "+" + rule.SpeedBonus(result.seconds);
                _values[2].text = (-(long)result.mistakes * rule.MistakeCost).ToString();
                _values[3].text = (-(long)result.hints * rule.HintCost).ToString();
                _totalLabel.text = GetLocalText(LanguageKey.finish_score);
                _totalValue.text = SudokuUIFormatting.Score(result.score, rule.MaxScore);
                _rules.text = timeRule + "\n" + string.Format(GetLocalText(LanguageKey.score_cost_rule),
                    rule.MistakeCost, rule.HintCost);
            }
            else
            {
                _labels[2].text = GetLocalText(LanguageKey.score_per_error);
                _labels[3].text = GetLocalText(LanguageKey.score_per_hint);
                string points = GetLocalText(LanguageKey.score_points);
                _values[0].text = string.Format(points, rule.BaseScore);
                _values[1].text = string.Format(GetLocalText(LanguageKey.score_up_to), rule.MaxBonus);
                _values[2].text = string.Format(points, -rule.MistakeCost);
                _values[3].text = string.Format(points, -rule.HintCost);
                _rules.text = timeRule + "\n" + GetLocalText(LanguageKey.score_revive_rule);
            }
        }

        protected override void OnInAnimation() => _animation.PlayIn(CompleteInAnimation);
        protected override void OnOutAnimation() => _animation.PlayOut(CompleteOutAnimation);
        protected override void OnClose()
        {
            _animation.Reset();
            base.OnClose();
        }
        protected override void OnDestroy()
        {
            _animation.Reset();
            base.OnDestroy();
        }
    }
}
