using GameLogic.Sudoku;
using TEngine;

namespace GameLogic
{
    public class AudioSystem : Singleton<AudioSystem>
    {
        private string _mainBgmPath = AudioDefine.None;
        

        public void PlayBgm(string audioPath , float volume = 1)
        {
            if (_mainBgmPath.Equals(audioPath))
            {
                return;
            }
            _mainBgmPath = audioPath;
            AudioAgent agent = GameModule.Audio.Play(AudioType.Music, audioPath , true , volume , true , false);
        }

        public void PlayAudio(string audioPath, float volume = 1f)
        {
            if (GameModule.Audio.SoundVolume <= .0001f) return;
            GameModule.Audio.Play(AudioType.Sound, audioPath, false, volume, true, true);
        }
        
        public void PlayDigit(SudokuSession session, int cell)
        {
            // 最后一格也会完成行、列、宫，只播放一次通关音。
            if (session.IsComplete) PlayAudio(AudioDefine.Win);
            else if (!session.IsLocked(cell)) PlayAudio(AudioDefine.Error);
            else if (session.CompletedRegions(cell) != SudokuCompletedRegion.None) PlayAudio(AudioDefine.Complete);
            else PlayAudio(AudioDefine.Fill);
        }

        public void SetMusicVolume(float volume)
        {
            GameModule.Audio.MusicVolume = volume;
        }
        
        public void SetSoundVolume(float volume)
        {
            GameModule.Audio.SoundVolume = volume;
        }
    }
}