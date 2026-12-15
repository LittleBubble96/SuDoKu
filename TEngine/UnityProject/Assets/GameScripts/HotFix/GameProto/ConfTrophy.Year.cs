namespace GameConfig.trophy
{
    public sealed partial class ConfTrophy
    {
        // 自动生成的月份沿用已发布的 yyyyMM 编号规则。
        public ConfTrophy(ConfTrophy template, int year)
        {
            Year = year;
            Month = template.Month;
            Id = year * 100 + Month;
            IconObtained = template.IconObtained;
            IconNotObtained = template.IconNotObtained;
            NameKey = template.NameKey;
            DescriptionKey = template.DescriptionKey;
            UnlockType = template.UnlockType;
            UnlockValue = template.UnlockValue;
            SortOrder = template.SortOrder;
        }
    }
}
