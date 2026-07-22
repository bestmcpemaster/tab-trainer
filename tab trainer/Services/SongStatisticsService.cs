using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    public sealed class SongStatisticsService
    {
        public SongStatistics Calculate(Song song)
        {
            ArgumentNullException.ThrowIfNull(song);

            int measureCount = song.Tracks
                .Sum(track => track.Measures.Count);

            int beatCount = song.Tracks
                .SelectMany(track => track.Measures)
                .Sum(measure => measure.Beats.Count);

            int noteCount = song.Tracks
                .SelectMany(track => track.Measures)
                .SelectMany(measure => measure.Beats)
                .Sum(beat => beat.Notes.Count);

            return new SongStatistics
            {
                TrackCount = song.Tracks.Count,
                MeasureCount = measureCount,
                BeatCount = beatCount,
                NoteCount = noteCount
            };
        }
    }
}