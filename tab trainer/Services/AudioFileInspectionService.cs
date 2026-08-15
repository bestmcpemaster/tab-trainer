using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Validates and decodes audio files, then measures the signal that will
    /// be supplied to future guitar-analysis services.
    /// </summary>
    public sealed class AudioFileInspectionService
    {
        private const int AnalysisBufferSize = 32768;

        private static readonly HashSet<string> SupportedExtensions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ".wav",
                ".flac",
                ".mp3",
                ".m4a",
                ".aac"
            };

        public string FileDialogFilter =>
            "Supported audio (*.wav;*.flac;*.mp3;*.m4a;*.aac)|" +
            "*.wav;*.flac;*.mp3;*.m4a;*.aac|" +
            "WAV files (*.wav)|*.wav|" +
            "FLAC files (*.flac)|*.flac|" +
            "MP3 files (*.mp3)|*.mp3|" +
            "AAC/M4A files (*.aac;*.m4a)|*.aac;*.m4a|" +
            "All files (*.*)|*.*";

        public bool CanInspect(
            string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            return SupportedExtensions.Contains(
                Path.GetExtension(filePath));
        }

        public Task<AudioFileMetadata> InspectAsync(
            string filePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            ValidateFile(filePath);

            return Task.Run(
                () => Inspect(
                    filePath,
                    progress,
                    cancellationToken),
                cancellationToken);
        }

        private static AudioFileMetadata Inspect(
            string filePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.0);

            using AudioFileReader reader =
                new(filePath);

            int sampleRate =
                reader.WaveFormat.SampleRate;

            int channelCount =
                reader.WaveFormat.Channels;

            if (sampleRate <= 0 ||
                channelCount <= 0)
            {
                throw new InvalidDataException(
                    "The audio file does not contain a valid PCM stream.");
            }

            float[] buffer =
                new float[AnalysisBufferSize];

            long sampleCount = 0;
            double sumOfSquares = 0.0;
            double peakLevel = 0.0;

            int samplesRead;

            while ((samplesRead = reader.Read(
                       buffer,
                       0,
                       buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                for (int sampleIndex = 0;
                     sampleIndex < samplesRead;
                     sampleIndex++)
                {
                    double sample =
                        buffer[sampleIndex];

                    double absoluteSample =
                        Math.Abs(sample);

                    peakLevel =
                        Math.Max(
                            peakLevel,
                            absoluteSample);

                    sumOfSquares +=
                        sample * sample;
                }

                sampleCount += samplesRead;

                if (reader.Length > 0)
                {
                    progress?.Report(
                        Math.Clamp(
                            (double)reader.Position /
                            reader.Length,
                            0.0,
                            1.0));
                }
            }

            if (sampleCount == 0)
            {
                throw new InvalidDataException(
                    "The selected file decoded successfully but contained no audio samples.");
            }

            double rmsLevel =
                Math.Sqrt(
                    sumOfSquares /
                    sampleCount);

            FileInfo fileInfo =
                new(filePath);

            progress?.Report(1.0);

            return new AudioFileMetadata
            {
                FilePath = fileInfo.FullName,
                FileName = fileInfo.Name,
                FormatName =
                    GetFormatName(
                        fileInfo.Extension),
                FileSizeBytes = fileInfo.Length,
                Duration = reader.TotalTime,
                SampleRate = sampleRate,
                ChannelCount = channelCount,
                PeakLevelPercent =
                    Math.Clamp(
                        peakLevel * 100.0,
                        0.0,
                        100.0),
                RmsLevelPercent =
                    Math.Clamp(
                        rmsLevel * 100.0,
                        0.0,
                        100.0)
            };
        }

        private void ValidateFile(
            string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    "An audio file path is required.",
                    nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    "The selected audio file could not be found.",
                    filePath);
            }

            if (!CanInspect(filePath))
            {
                string extension =
                    Path.GetExtension(filePath);

                throw new NotSupportedException(
                    $"The audio file type '{extension}' is not supported.");
            }
        }

        private static string GetFormatName(
            string extension)
        {
            return extension.ToLowerInvariant() switch
            {
                ".wav" => "WAV",
                ".flac" => "FLAC",
                ".mp3" => "MP3",
                ".m4a" => "M4A / AAC",
                ".aac" => "AAC",
                _ => extension.TrimStart('.').ToUpperInvariant()
            };
        }
    }
}
