namespace tab_trainer.Playback;

public sealed class PlaybackUpdateResult
{
    public double CurrentPosition { get; init; }

    public bool HasReachedPlayLine { get; init; }

    public bool IsRunning { get; init; }

    public bool NoteCompleted { get; init; }

    public bool PlaybackCompleted { get; init; }
}