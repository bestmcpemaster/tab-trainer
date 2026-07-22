using tab_trainer.Models;

namespace tab_trainer.Results;

public sealed class SongImportResult
{
    public bool Success { get; init; }

    public Song Song { get; init; } = null!;

    public SongStatistics? Statistics { get; init; }

    public string InformationText { get; init; } = string.Empty;

    public string StatusMessage { get; init; } = string.Empty;
}