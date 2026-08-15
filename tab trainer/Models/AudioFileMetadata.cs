using System;

namespace tab_trainer.Models
{
    /// <summary>
    /// Describes a decoded audio source prepared for later guitar analysis.
    /// </summary>
    public sealed class AudioFileMetadata
    {
        public string FilePath { get; init; } =
            string.Empty;

        public string FileName { get; init; } =
            string.Empty;

        public string FormatName { get; init; } =
            string.Empty;

        public long FileSizeBytes { get; init; }

        public TimeSpan Duration { get; init; }

        public int SampleRate { get; init; }

        public int ChannelCount { get; init; }

        public double PeakLevelPercent { get; init; }

        public double RmsLevelPercent { get; init; }
    }
}
