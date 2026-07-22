using tab_trainer.Models;
using tab_trainer.Results;

namespace tab_trainer.Services
{
    public sealed class SongImportCoordinator
    {
        private readonly GuitarProService _guitarProService;
        private readonly SongStatisticsService _songStatisticsService;
        private readonly SongInformationFormatter _songInformationFormatter;

        public SongImportCoordinator(
            GuitarProService guitarProService,
            SongStatisticsService songStatisticsService,
            SongInformationFormatter songInformationFormatter)
        {
            _guitarProService = guitarProService;
            _songStatisticsService = songStatisticsService;
            _songInformationFormatter = songInformationFormatter;
        }

        public SongImportResult Import(string fileName)
        {
            Song song = _guitarProService.Load(fileName);

            SongStatistics statistics =
                _songStatisticsService.Calculate(song);

            string informationText =
                _songInformationFormatter.Format(
                    song,
                    statistics);

            return new SongImportResult
            {
                Success = true,
                Song = song,
                Statistics = statistics,
                InformationText = informationText,
                StatusMessage =
                    $"Loaded {statistics.NoteCount:N0} notes from {song.Title}"
            };
        }
    }
}