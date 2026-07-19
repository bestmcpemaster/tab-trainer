using System.Collections.Generic;

namespace tab_trainer.Models
{
    /// <summary>
    /// Represents a song imported from a tablature or music file.
    /// </summary>
    public sealed class Song
    {
        public string Title { get; set; } = "Untitled";

        public string Artist { get; set; } = "Unknown artist";

        public string Album { get; set; } = string.Empty;

        public int Tempo { get; set; } = 120;

        public int TimeSignatureNumerator { get; set; } = 4;

        public int TimeSignatureDenominator { get; set; } = 4;

        public List<SongTrack> Tracks { get; } = new();
    }
}
