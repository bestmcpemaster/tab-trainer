using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        public static byte[] RenderWave(
            Song song,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(song);

            List<SongNote> songNotes = song.Tracks
                .SelectMany(track => track.Measures)
                .SelectMany(measure => measure.Beats)
                .SelectMany(beat => beat.Notes)
                .Where(note =>
                    note.StringNumber >= 1 &&
                    note.StringNumber <= 6 &&
                    note.Fret >= 0 &&
                    note.Fret <= 24)
                .OrderBy(note => note.StartTimeSeconds)
                .ThenBy(note => note.StringNumber)
                .ToList();

            GuitarTabDraft draft = new()
            {
                Title = song.Title,
                Tempo = song.Tempo,
                DurationSeconds = songNotes.Count == 0
                    ? 0.0
                    : songNotes.Max(note =>
                        note.StartTimeSeconds +
                        Math.Max(0.10, note.DurationSeconds))
            };

            List<MappedSongNote> mappedNotes = new();

            foreach (SongNote songNote in songNotes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                GuitarTabNoteDraft draftNote = new()
                    {
                        StartTimeSeconds = songNote.StartTimeSeconds,
                        DurationSeconds = songNote.DurationSeconds,
                        StringNumber = songNote.StringNumber,
                        Fret = songNote.Fret,
                        Confidence = Math.Clamp(
                            songNote.Velocity / 127.0,
                            0.0,
                            1.0),
                        IsHammerOn = songNote.IsHammerOn,
                        IsPullOff = songNote.IsPullOff,
                        IsSlide = songNote.IsSlide,
                        SlideSemitones = songNote.SlideSemitones,
                        IsBend = songNote.IsBend,
                        BendSemitones = songNote.BendSemitones,
                        HasVibrato = songNote.HasVibrato
                    };

                draft.Notes.Add(draftNote);
                mappedNotes.Add(
                    new MappedSongNote(
                        songNote,
                        draftNote));
            }

            MergeTiedNotes(
                draft,
                mappedNotes);

            foreach (IGrouping<int, GuitarTabNoteDraft> stringGroup in
                     draft.Notes.GroupBy(note => note.StringNumber))
            {
                List<GuitarTabNoteDraft> ordered = stringGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    GuitarTabNoteDraft origin = ordered[index];
                    GuitarTabNoteDraft destination = ordered[index + 1];

                    if (!origin.IsHammerOn && !origin.IsPullOff)
                    {
                        continue;
                    }

                    double originEnd =
                        origin.StartTimeSeconds +
                        origin.DurationSeconds;

                    if (destination.StartTimeSeconds <= originEnd + 0.15)
                    {
                        destination.IsLegatoDestination = true;
                    }
                }
            }

            return RenderWave(
                draft,
                cancellationToken);
        }

        private static void MergeTiedNotes(
            GuitarTabDraft draft,
            IEnumerable<MappedSongNote> mappedNotes)
        {
            foreach (IGrouping<int, MappedSongNote> stringGroup in
                     mappedNotes.GroupBy(item =>
                         item.Source.StringNumber))
            {
                List<MappedSongNote> ordered = stringGroup
                    .OrderBy(item =>
                        item.Source.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    MappedSongNote current = ordered[index];
                    MappedSongNote next = ordered[index + 1];

                    double currentEnd =
                        current.Draft.StartTimeSeconds +
                        current.Draft.DurationSeconds;

                    bool isTieContinuation =
                        current.Source.IsTie ||
                        next.Source.IsTie;

                    if (!isTieContinuation ||
                        current.Source.Fret != next.Source.Fret ||
                        next.Source.StartTimeSeconds > currentEnd + 0.05)
                    {
                        continue;
                    }

                    double mergedEnd = Math.Max(
                        currentEnd,
                        next.Draft.StartTimeSeconds +
                            next.Draft.DurationSeconds);

                    current.Draft.DurationSeconds =
                        mergedEnd -
                        current.Draft.StartTimeSeconds;

                    current.Draft.IsHammerOn |=
                        next.Draft.IsHammerOn;

                    current.Draft.IsPullOff |=
                        next.Draft.IsPullOff;

                    current.Draft.IsSlide |=
                        next.Draft.IsSlide;

                    if (next.Draft.IsSlide)
                    {
                        current.Draft.SlideSemitones =
                            next.Draft.SlideSemitones;
                    }

                    current.Draft.HasVibrato |=
                        next.Draft.HasVibrato;

                    if (next.Draft.IsBend)
                    {
                        current.Draft.IsBend = true;
                        current.Draft.BendSemitones = Math.Max(
                            current.Draft.BendSemitones,
                            next.Draft.BendSemitones);
                    }

                    draft.Notes.Remove(next.Draft);
                    ordered.RemoveAt(index + 1);
                    index--;
                }
            }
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

        public void Unload()
        {
            ThrowIfDisposed();
            DisposePlaybackResources();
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

        private sealed record MappedSongNote(
            SongNote Source,
            GuitarTabNoteDraft Draft);
    }
}
