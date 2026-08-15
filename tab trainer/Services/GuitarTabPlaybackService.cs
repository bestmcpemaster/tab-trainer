using NAudio.Wave;
using System;
using System.IO;
using System.Threading;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Renders the editable tab from real electric-guitar recordings, then
    /// preserves the recorded pickup tone through a transparent mix bus before
    /// handing the stereo WAV to NAudio.
    /// </summary>
    public sealed class GuitarTabPlaybackService : IDisposable
    {
        private const int SampleRate = GuitarSampleLibrary.SampleRate;
        private const int ChannelCount = GuitarSampleLibrary.ChannelCount;

        private WaveOutEvent? _output;
        private WaveFileReader? _reader;
        private MemoryStream? _waveStream;
        private bool _isDisposed;

        public event EventHandler? PlaybackStopped;

        public bool IsPlaying =>
            _output?.PlaybackState == PlaybackState.Playing;

        public bool IsPaused =>
            _output?.PlaybackState == PlaybackState.Paused;

        public double DurationSeconds =>
            _reader?.TotalTime.TotalSeconds ?? 0.0;

        public double PositionSeconds
        {
            get => _reader?.CurrentTime.TotalSeconds ?? 0.0;
            set
            {
                ThrowIfDisposed();

                if (_reader is null)
                {
                    return;
                }

                _reader.CurrentTime = TimeSpan.FromSeconds(
                    Math.Clamp(
                        value,
                        0.0,
                        DurationSeconds));
            }
        }

        public static byte[] RenderWave(
            GuitarTabDraft draft,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(draft);
            cancellationToken.ThrowIfCancellationRequested();

            float[] mixedSamples = GuitarSampleLibrary.RenderStereo(
                draft,
                cancellationToken);

            ApplyTransparentMixBus(
                mixedSamples,
                cancellationToken);

            return WriteWave(
                mixedSamples,
                cancellationToken);
        }

        public void LoadWave(
            byte[] waveData)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(waveData);

            DisposePlaybackResources();

            _waveStream = new MemoryStream(
                waveData,
                writable: false);

            _reader = new WaveFileReader(_waveStream);
            _output = new WaveOutEvent();
            _output.PlaybackStopped += Output_PlaybackStopped;
            _output.Init(_reader);
        }

        public void Play()
        {
            ThrowIfDisposed();

            if (_output is null || _reader is null)
            {
                throw new InvalidOperationException(
                    "Load a rendered guitar preview before playing it.");
            }

            if (_reader.CurrentTime >=
                _reader.TotalTime - TimeSpan.FromMilliseconds(10))
            {
                _reader.CurrentTime = TimeSpan.Zero;
            }

            _output.Play();
        }

        public void Pause()
        {
            ThrowIfDisposed();
            _output?.Pause();
        }

        public void Stop()
        {
            ThrowIfDisposed();
            _output?.Stop();

            if (_reader is not null)
            {
                _reader.CurrentTime = TimeSpan.Zero;
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            DisposePlaybackResources();
            _isDisposed = true;
        }

        private static void ApplyTransparentMixBus(
            float[] samples,
            CancellationToken cancellationToken)
        {
            // Distorting the combined chord bus creates intermodulation that
            // is not present when a real guitar hits an amp. Preserve the
            // recorded DI pickup character and only attenuate when overlapping
            // voices would clip the rendered file.
            float peak = 0.0f;
            for (int sampleIndex = 0;
                 sampleIndex < samples.Length;
                 sampleIndex++)
            {
                if (sampleIndex % 16384 == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                peak = Math.Max(
                    peak,
                    Math.Abs(samples[sampleIndex]));
            }

            if (peak <= 0.94f)
            {
                return;
            }

            float scale = 0.94f / peak;

            for (int sampleIndex = 0;
                 sampleIndex < samples.Length;
                 sampleIndex++)
            {
                samples[sampleIndex] *= scale;
            }
        }

        private static byte[] WriteWave(
            float[] samples,
            CancellationToken cancellationToken)
        {
            using MemoryStream stream = new();

            using (WaveFileWriter writer = new(
                       stream,
                       WaveFormat.CreateIeeeFloatWaveFormat(
                           SampleRate,
                           ChannelCount)))
            {
                for (int sampleIndex = 0;
                     sampleIndex < samples.Length;
                     sampleIndex++)
                {
                    if (sampleIndex % 16384 == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    writer.WriteSample(samples[sampleIndex]);
                }
            }

            return stream.ToArray();
        }

        private void Output_PlaybackStopped(
            object? sender,
            StoppedEventArgs e)
        {
            PlaybackStopped?.Invoke(
                this,
                EventArgs.Empty);
        }

        private void DisposePlaybackResources()
        {
            if (_output is not null)
            {
                _output.PlaybackStopped -= Output_PlaybackStopped;
                _output.Dispose();
                _output = null;
            }

            _reader?.Dispose();
            _reader = null;

            _waveStream?.Dispose();
            _waveStream = null;
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(
                _isDisposed,
                this);
        }
    }
}
