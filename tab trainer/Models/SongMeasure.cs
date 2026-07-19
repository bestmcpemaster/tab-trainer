using System.Collections.Generic;

namespace tab_trainer.Models
{
    /// <summary>
    /// Represents one numbered measure in a song track.
    /// </summary>
    public sealed class SongMeasure
    {
        public int Number { get; set; }

        public int TimeSignatureNumerator { get; set; } = 4;

        public int TimeSignatureDenominator { get; set; } = 4;

        public List<SongBeat> Beats { get; } = new();
    }
}
