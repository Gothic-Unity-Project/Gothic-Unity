using System;
using System.IO;
using NVorbis;

namespace Gothic.Core.Domain.Audio
{
    /// <summary>
    /// Streams Ogg Vorbis music into Unity's audio callback (stereo, 44.1 kHz): the current track, the previous one
    /// fading out, loops from the track's loop offset. Play()/Stop() come from the main thread, Render() runs on the
    /// audio thread - requests are handed over through one volatile field.
    /// Used for the mods that play OGG files themselves instead of DirectMusic: The Chronicles Of Myrtana (its
    /// KmLib.dll played the soundtrack with BASS) and Dolina Zombie (its scripts call CMusic.dll).
    /// </summary>
    public class OggMusicPlayer
    {
        private const int _outputRate = 44100;
        private const int _sourceChunkFrames = 4096;

        private sealed class Request
        {
            public byte[] Ogg;
            public string Name;
            public int LoopOffsetMs;
            public int FadeInMs;
            public int FadeOutMs;
            public bool IsStop;
        }

        private sealed class Voice
        {
            public string Name;
            public VorbisReader Reader;
            public int Channels;
            public double Step;
            public long LoopStartSample;
            public float[] Source;
            public int SourceFrames;
            public double Position;
            public float Gain;
            public float GainPerFrame;
            public bool IsFinished;
        }

        private volatile Request _pending;
        private Voice _current;
        private Voice _fadingOut;
        private volatile float _volume = 1f;

        public string CurrentName { get; private set; }

        /// <summary>
        /// 0..1 on top of the music volume, e.g. quieter while somebody talks.
        /// </summary>
        public float Volume
        {
            get => _volume;
            set => _volume = Math.Clamp(value, 0f, 1f);
        }

        public void Play(byte[] ogg, string name, int loopOffsetMs, int fadeInMs, int fadeOutMs)
        {
            CurrentName = name;
            _pending = new Request
            {
                Ogg = ogg, Name = name, LoopOffsetMs = loopOffsetMs, FadeInMs = fadeInMs, FadeOutMs = fadeOutMs
            };
        }

        public void Stop(int fadeOutMs)
        {
            CurrentName = null;
            _pending = new Request { IsStop = true, FadeOutMs = fadeOutMs };
        }

        /// <summary>
        /// Audio thread: fills interleaved stereo samples.
        /// </summary>
        public void Render(float[] data)
        {
            var request = _pending;
            if (request != null)
            {
                _pending = null;
                Apply(request);
            }

            Array.Clear(data, 0, data.Length);
            Mix(_current, data, _volume);
            Mix(_fadingOut, data, _volume);
            if (_fadingOut is { IsFinished: true })
            {
                _fadingOut.Reader?.Dispose();
                _fadingOut = null;
            }
            if (_current is { IsFinished: true })
            {
                _current.Reader?.Dispose();
                _current = null;
            }
        }

        private void Apply(Request request)
        {
            // The old track fades out (a third one, still fading, is cut).
            _fadingOut?.Reader?.Dispose();
            _fadingOut = _current;
            if (_fadingOut != null)
                _fadingOut.GainPerFrame = -1f / Math.Max(1, MsToFrames(request.FadeOutMs));
            _current = null;

            if (request.IsStop || request.Ogg == null)
                return;

            var reader = new VorbisReader(new MemoryStream(request.Ogg), true);
            _current = new Voice
            {
                Name = request.Name,
                Reader = reader,
                Channels = Math.Max(1, reader.Channels),
                Step = (double)reader.SampleRate / _outputRate,
                LoopStartSample = (long)request.LoopOffsetMs * reader.SampleRate / 1000,
                Source = new float[_sourceChunkFrames * Math.Max(1, reader.Channels)],
                Gain = request.FadeInMs > 0 ? 0f : 1f,
                GainPerFrame = 1f / Math.Max(1, MsToFrames(request.FadeInMs))
            };
        }

        private static int MsToFrames(int ms)
        {
            return (int)((long)ms * _outputRate / 1000);
        }

        private static void Mix(Voice voice, float[] data, float volume)
        {
            if (voice == null || voice.IsFinished)
                return;

            for (var i = 0; i + 1 < data.Length; i += 2)
            {
                if (!TryGetFrame(voice, out var left, out var right))
                {
                    voice.IsFinished = true;
                    return;
                }

                voice.Gain = Math.Clamp(voice.Gain + voice.GainPerFrame, 0f, 1f);
                if (voice.GainPerFrame < 0f && voice.Gain <= 0f)
                {
                    voice.IsFinished = true;
                    return;
                }

                data[i] += left * voice.Gain * volume;
                data[i + 1] += right * voice.Gain * volume;
                voice.Position += voice.Step;
            }
        }

        /// <summary>
        /// The frame at the voice's position, linearly interpolated (tracks may not be 44.1 kHz).
        /// </summary>
        private static bool TryGetFrame(Voice voice, out float left, out float right)
        {
            left = right = 0f;
            var index = (int)voice.Position;
            if (index + 1 >= voice.SourceFrames && !FillSource(voice))
                return false;

            index = (int)voice.Position;
            var fraction = (float)(voice.Position - index);
            var next = Math.Min(index + 1, voice.SourceFrames - 1);
            var channels = voice.Channels;
            var source = voice.Source;

            var l0 = source[index * channels];
            var l1 = source[next * channels];
            left = l0 + (l1 - l0) * fraction;
            if (channels > 1)
            {
                var r0 = source[index * channels + 1];
                var r1 = source[next * channels + 1];
                right = r0 + (r1 - r0) * fraction;
            }
            else
            {
                right = left;
            }
            return true;
        }

        /// <summary>
        /// Keeps the last frame (for interpolation) and decodes the next chunk; at the end it jumps to the loop offset.
        /// </summary>
        private static bool FillSource(Voice voice)
        {
            var channels = voice.Channels;
            var keep = 0;
            if (voice.SourceFrames > 0)
            {
                Array.Copy(voice.Source, (voice.SourceFrames - 1) * channels, voice.Source, 0, channels);
                keep = 1;
                voice.Position -= voice.SourceFrames - 1;
            }
            else
            {
                voice.Position = 0;
            }

            var read = Read(voice, keep);
            if (read == 0)
            {
                // Loop: from the track's loop offset.
                try
                {
                    voice.Reader.SeekTo(voice.LoopStartSample, SeekOrigin.Begin);
                }
                catch (Exception)
                {
                    return false;
                }
                read = Read(voice, keep);
                if (read == 0)
                    return false;
            }

            voice.SourceFrames = keep + read;
            return voice.SourceFrames >= 2;
        }

        private static int Read(Voice voice, int keepFrames)
        {
            var channels = voice.Channels;
            var count = voice.Source.Length - keepFrames * channels;
            var samples = voice.Reader.ReadSamples(voice.Source, keepFrames * channels, count);
            return samples / channels;
        }
    }
}
