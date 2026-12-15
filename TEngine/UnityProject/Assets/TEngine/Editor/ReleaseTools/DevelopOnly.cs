using YooAsset.Editor;

namespace TEngine
{
    [DisplayName("仅开发模式启用")]
    public sealed class DevelopOnly : IActiveRule
    {
        public bool IsActiveGroup(GroupData data)
        {
            return ReleaseTools.CurrentBuildMode != EBuildMode.Release;
        }
    }
}
