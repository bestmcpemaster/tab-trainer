namespace tab_trainer.Playback
{
    public sealed class PlaybackSession
    {
        private readonly PlaybackController _playbackController = new();

        private bool _noteCompleted;

        public PlaybackState State { get; private set; } =
            PlaybackState.Idle;

        public bool IsRunning =>
            State == PlaybackState.Playing;

        public double CurrentPosition =>
            _playbackController.CurrentPosition;

        public bool NoteCompleted =>
            _noteCompleted;

        public void Start(
            double startX,
            double playLineX)
        {
            _noteCompleted = false;
            State = PlaybackState.Playing;

            _playbackController.Start(
                startX,
                playLineX);
        }

        public PlaybackUpdateResult Update()
        {
            PlaybackUpdateResult update =
                _playbackController.Update();

            _noteCompleted =
                update.NoteCompleted;

            return update;
        }

        public void RestartNote(double startX)
        {
            _noteCompleted = false;

            _playbackController.RestartNote(startX);
        }

        public void Stop()
        {
            _noteCompleted = false;
            State = PlaybackState.Idle;

            _playbackController.Stop();
        }
        public void Complete()
        {
            _noteCompleted = false;
            State = PlaybackState.Finished;

            _playbackController.Stop();
        }
    }
}