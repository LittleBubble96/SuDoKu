using System;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using TEngine;

namespace GameLogic.Data
{
    public sealed class GameCacheManager
    {
        public GameCacheData CacheData { get; private set; } = new GameCacheData();
        private readonly IReadCacheFileSystem _fileSystem;
        private string _pendingJson;
        private bool _writing, _stopping;
        public GameCacheManager(IReadCacheFileSystem fileSystem = null)
        {
            _fileSystem = fileSystem ?? GenerateFileSystem();
        }
        private static IReadCacheFileSystem GenerateFileSystem()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WeChatReadCacheFileSystem();
#else
            return new WindowReadCacheFileSystem();
#endif
        }
        public async UniTask LoadAsync()
        {
            try
            {
                string json = await _fileSystem.ReadCacheAsync();
                if (!string.IsNullOrEmpty(json))
                {
                    CacheData = JsonConvert.DeserializeObject<GameCacheData>(json) ?? new GameCacheData();
                }
            }
            catch (Exception error) { Log.Warning("[GameCache] 读取失败，使用初始数据: " + error.Message); }
            CacheData.InitAll();
        }
        public void Save()
        {
            if (_stopping) return;
            _pendingJson = JsonConvert.SerializeObject(CacheData);
            if (!_writing) WritePendingAsync().Forget();
        }

        private async UniTaskVoid WritePendingAsync()
        {
            _writing = true;
            try
            {
                while (_pendingJson != null && !_stopping)
                {
                    string json = _pendingJson;
                    _pendingJson = null;
                    try
                    {
                        await _fileSystem.WriteCacheAsync(json);
                    }
                    catch (Exception error)
                    {
                        Log.Error("[GameCache] 保存失败: " + error.Message);
                        if (_pendingJson != null) continue;
                        if (!_stopping) _pendingJson = json;
                        break;
                    }
                }
            }
            finally { _writing = false; }
        }

        public async UniTask FlushAsync()
        {
            Save();
            if (_writing) await UniTask.WaitUntil(() => !_writing);
            if (_pendingJson != null) throw new System.IO.IOException("存档尚未写入磁盘。");
        }
        public void FlushOnQuit()
        {
            if (_stopping) return;
            _stopping = true; _pendingJson = null;
            try { _fileSystem.FlushOnQuit(JsonConvert.SerializeObject(CacheData)); }
            catch (Exception error) { Log.Error("[GameCache] 退出保存失败: " + error.Message); }
        }
    }
}
