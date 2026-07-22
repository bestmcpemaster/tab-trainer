using tab_trainer.Models;

namespace tab_trainer.Services
{
    public sealed class SongInformationFormatter
    {
        public string Format(
            Song song,
            SongStatistics statistics)
        {
            ArgumentNullException.ThrowIfNull(song);
            ArgumentNullException.ThrowIfNull(statistics);

            return
                $"Title: {song.Title}\n" +
                $"Artist: {song.Artist}\n" +
                $"Album: {song.Album}\n" +
                $"Tempo: {song.Tempo} BPM\n" +
                $"Time signature: " +
                $"{song.TimeSignatureNumerator}/" +
                $"{song.TimeSignatureDenominator}\n\n" +
                $"Tracks: {statistics.TrackCount:N0}\n" +
                $"Measures: {statistics.MeasureCount:N0}\n" +
                $"Beats: {statistics.BeatCount:N0}\n" +
                $"Notes: {statistics.NoteCount:N0}";
        }
    }
}