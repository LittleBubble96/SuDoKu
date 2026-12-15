using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameLogic
{
    public sealed class WindowReadCacheFileSystem : IReadCacheFileSystem
    {
        private readonly string _path = Path.Combine(Application.persistentDataPath, "game_cache.json");
        private static readonly SemaphoreSlim WriteLock = new SemaphoreSlim(1, 1);

        public async UniTask<string> ReadCacheAsync()
        {
            if (!File.Exists(_path)) return null;
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }

        public async UniTask WriteCacheAsync(string json) => await WriteFileAsync(json);

        // 退出时同步等待最后一次写入，锁内的异步操作不能依赖 Unity 主线程。
        public void FlushOnQuit(string json) => WriteFileAsync(json).GetAwaiter().GetResult();

        private async Task WriteFileAsync(string json)
        {
            await WriteLock.WaitAsync().ConfigureAwait(false);
            try
            {
                string temp = _path + ".tmp";
                await File.WriteAllTextAsync(temp, json, Encoding.UTF8).ConfigureAwait(false);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(_path)) File.Replace(temp, _path, null);
                        else File.Move(temp, _path);
                        return;
                    }
                    catch (IOException) when (attempt < 3 && File.Exists(temp))
                    {
                        await Task.Delay(50 * (attempt + 1)).ConfigureAwait(false);
                    }
                }
            }
            finally { WriteLock.Release(); }
        }
    }
}
