using System.Collections.Generic;

namespace tab_trainer.Models
{
    /// <summary>
    /// Represents one playable track in a song.
    /// </summary>
    public sealed class SongTrack
    {
        public string Name { get; set; } = "Track";

        public string Instrument { get; set; } = "Guitar";

        /// <summary>
        /// MIDI note numbers for the open strings, ordered from string 1 to
        /// the lowest-numbered string in the instrument.
        /// Standard six-string guitar tuning is E4, B3, G3, D3, A2, E2.
        /// </summary>
        public List<int> Tuning { get; } = new()
        {
            64,
            59,
            55,
            50,
            45,
            40
        };

        public List<SongMeasure> Measures { get; } = new();
    }
}
