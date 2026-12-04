using UnityEngine;

namespace PoseSnake.Audio
{
    internal enum MusicTrack
    {
        Menu,
        Classic,
        Demon
    }

    /// <summary>One voice for all phases. UI navigation never retriggers Menu.</summary>
    internal sealed class SfxMusic
    {
        internal const string ResourceRoot = "SnakeAudio/";
        private static readonly string[] ClipNames = { "MenuLoop", "ClassicLoop", "DemonLoop" };
        private readonly AudioSource _voice;
        private readonly AudioClip[] _clips = new AudioClip[ClipNames.Length];
        private readonly bool[] _requested = new bool[ClipNames.Length];
        private MusicTrack _track;
        private bool _gamePaused;
        private bool _paused;

        internal SfxMusic(GameObject host)
        {
            _voice = host.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.loop = true;
            _voice.spatialBlend = 0f;
            _voice.priority = 80;
            _voice.volume = 0.35f;
        }

        internal void Select(MusicTrack track, bool restart, bool wanted, bool muted)
        {
            if (track != _track || restart)
            {
                Stop();
                _voice.clip = null;
                _track = track;
            }
            _gamePaused = false;
            Refresh(wanted, muted);
        }

        internal void SetPaused(bool paused, bool wanted, bool muted)
        {
            _gamePaused = _track != MusicTrack.Menu && paused;
            Refresh(wanted, muted);
        }

        internal void Stop()
        {
            _voice.Stop();
            _paused = false;
        }

        internal void Refresh(bool wanted, bool muted)
        {
            if (!wanted)
            {
                Stop();
                return;
            }

            if (muted || _gamePaused)
            {
                if (_voice.isPlaying)
                {
                    _voice.Pause();
                    _paused = true;
                    Debug.Log("[SnakeAudio] pause " + _track + " sample=" + _voice.timeSamples);
                }
                return;
            }

            if (_paused)
            {
                _voice.UnPause();
                _paused = false;
                Debug.Log("[SnakeAudio] resume " + _track + " sample=" + _voice.timeSamples + " playing=" + _voice.isPlaying);
                return;
            }
            if (_voice.isPlaying) return;

            int index = (int)_track;
            if (!_requested[index])
            {
                _requested[index] = true;
                _clips[index] = Resources.Load<AudioClip>(ResourceRoot + ClipNames[index]);
                if (_clips[index] == null)
                    Debug.LogError("[SnakeAudio] missing BGM: " + ClipNames[index]);
            }
            AudioClip clip = _clips[index];
            if (clip == null) return;

            _voice.clip = clip;
            _voice.Play();
            Debug.Log("[SnakeAudio] play " + clip.name + " samples=" + clip.samples + " rate=" + clip.frequency
                + " load=" + clip.loadType + " loop=" + _voice.loop + " playing=" + _voice.isPlaying);
        }
    }
}
