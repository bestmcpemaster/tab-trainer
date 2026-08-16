using Microsoft.Win32;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using tab_trainer.Data;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Presentation;
using tab_trainer.Results;
using tab_trainer.Services;

namespace tab_trainer
{
    public partial class MainWindow : Window
    {
        private Song? _loadedSong;

        private readonly SongImportCoordinator _songImportCoordinator;
        private readonly PlaybackSession _playbackSession = new();
        private readonly ChordPresenter _chordPresenter;
        private readonly AudioInputService _audioInputService;
        private readonly AudioInputMenuPresenter _audioInputMenuPresenter;
        private readonly DetectionFilterService
            _performanceDetectionService;
        private readonly PerformanceEvaluator
            _performanceEvaluator = new();
        private readonly PracticeModeController
            _practiceModeController = new();
        private readonly PlaybackLoopController
            _playbackLoopController = new();
        private readonly GuitarTabPlaybackService
            _referenceAudioPlayback = new();

        private bool _isPerformanceInputRunning;
        private bool _isReferenceAudioPrepared;
        private bool _isClosing;
        private double _lastReferenceSyncPlaybackTime =
            double.NegativeInfinity;
        private CancellationTokenSource?
            _referenceAudioRenderCancellation;

        public MainWindow()
        {
            InitializeComponent();

            _audioInputService =
                new AudioInputService();

            PolyphonicGuitarDetectionService performancePitchDetection =
                new(
                    _audioInputService);

            _performanceDetectionService =
                new DetectionFilterService(
                    performancePitchDetection)
                {
                    // Stabilize each pitch separately so changing chord sets
                    // can build through a strum while one-frame slide noise
                    // is rejected before it reaches scoring.
                    StabilizeNotesIndependently = true,
                    RequiredStableFrames = 3,
                    MaximumStableCentsRange = 18.0
                };

            _performanceDetectionService.DetectionAvailable +=
                PerformanceDetectionService_DetectionAvailable;

            _audioInputMenuPresenter =
                new AudioInputMenuPresenter(
                    SelectInputDeviceMenu,
                    RefreshInputDevicesMenu,
                    _audioInputService);

            _audioInputMenuPresenter.Initialize();

            Highway.SetPlaybackTimeline(
                _playbackSession.Timeline);

            TabTimeline.SeekRequested +=
                TabTimeline_SeekRequested;

            TabTimeline.LoopStartRequested +=
                TabTimeline_LoopStartRequested;

            TabTimeline.LoopEndRequested +=
                TabTimeline_LoopEndRequested;

            _chordPresenter = new ChordPresenter(
                ChordsMenu,
                ChordDiagram,
                CurrentChordNameText,
                StrumDirectionText,
                StrumDirectionLabel);

            _chordPresenter.ChordSelected +=
                ChordPresenter_ChordSelected;

            _songImportCoordinator = new SongImportCoordinator(
                new GuitarProService(),
                new SongStatisticsService(),
                new SongInformationFormatter());

            CompositionTarget.Rendering += OnRendering;

            _chordPresenter.Initialize("G");

            UpdateStatus(
                "Ready",
                StatusKind.Ready);

            Closed += MainWindow_Closed;
        }

        private void ChordPresenter_ChordSelected(
            object? sender,
            ChordShape chord)
        {
            UpdateStatus(
                $"Selected chord: {chord.Name}",
                StatusKind.Information);
        }

        private void StartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_playbackSession.IsRunning)
            {
                return;
            }

            if (!Highway.HasPlayableNotes)
            {
                UpdateStatus(
                    "Import a song containing playable guitar notes before starting",
                    StatusKind.Warning);

                MessageBox.Show(
                    "Please import a song containing playable six-string guitar notes.",
                    "Tab Trainer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            double activationSongTime =
                GetCurrentSongTime();

            if (activationSongTime >=
                _playbackSession.Timeline
                    .DurationSeconds - 0.001)
            {
                _playbackSession.Reset();
                activationSongTime = 0.0;
                TabTimeline.SetCurrentTime(0.0);
            }

            Highway.ResetNote();

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(
                activationSongTime);

            bool isReferencePlaybackRequested =
                ReferenceAudioToggle.IsChecked == true;

            bool isEvaluationActive =
                !isReferencePlaybackRequested &&
                StartPerformanceInput();

            _playbackSession.Start();
            SynchronizeReferenceAudio(
                forceSeek: true);

            UpdateStatus(
                GetPlaybackStartedMessage(
                    isEvaluationActive),
                isEvaluationActive
                    ? StatusKind.Listening
                    : StatusKind.Warning);
        }

        private void StopButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Stop();
            _referenceAudioPlayback.Pause();
            StopPerformanceInput();

            _practiceModeController.Reset(
                GetCurrentSongTime());

            UpdateStatus(
                "Playback stopped",
                StatusKind.Ready);
        }

        private void RestartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Reset();
            _referenceAudioPlayback.Stop();
            StopPerformanceInput();

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(
                0.0);

            Highway.ResetNote();
            TabTimeline.SetCurrentTime(0.0);

            UpdateStatus(
                "Returned to the beginning",
                StatusKind.Information);
        }

        private void AnimationTimer_Tick(
            object? sender,
            EventArgs e)
        {
            double playbackTimeSeconds =
                _playbackSession.CurrentTimeSeconds;

            double songTimeSeconds =
                Highway.GetSongPlaybackTime(
                    playbackTimeSeconds);

            if (_playbackLoopController
                .TryGetLoopDestination(
                    songTimeSeconds,
                    out double loopDestination))
            {
                SeekToSongTime(
                    loopDestination,
                    announce: false);

                return;
            }

            TabTimeline.SetCurrentTime(
                songTimeSeconds);

            if (_isPerformanceInputRunning)
            {
                _performanceEvaluator.MarkReachedNotes(
                    _playbackSession.Timeline,
                    songTimeSeconds);
            }

            bool shouldPracticeWait =
                _isPerformanceInputRunning &&
                _practiceModeController.ShouldWait(
                    _playbackSession.Timeline,
                    songTimeSeconds);

            if (shouldPracticeWait)
            {
                _playbackSession.Pause();
                _referenceAudioPlayback.Pause();
            }
            else
            {
                SynchronizeReferenceAudio(
                    forceSeek: false);
            }

            bool noteDisplayed =
                Highway.UpdatePlaybackFrame(
                    playbackTimeSeconds);

            if (shouldPracticeWait)
            {
                UpdatePracticeWaitStatus();

                return;
            }

            if (noteDisplayed)
            {
                return;
            }

            _playbackSession.Complete();
            _referenceAudioPlayback.Stop();
            StopPerformanceInput();

            _practiceModeController.Reset(
                0.0);

            TabTimeline.SetCurrentTime(
                _playbackSession.Timeline
                    .DurationSeconds);

            UpdateStatus(
                "Reached the end of the imported notes",
                StatusKind.Success);
        }

        private void OnRendering(
            object? sender,
            EventArgs e)
        {
            if (_playbackSession.State != PlaybackState.Playing)
            {
                return;
            }

            AnimationTimer_Tick(sender, e);
        }

        private void OpenTuner_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_playbackSession.IsRunning)
            {
                _playbackSession.Stop();
                _referenceAudioPlayback.Pause();
                StopPerformanceInput();

                _practiceModeController.Reset(
                    Highway.GetSongPlaybackTime(0.0));

                UpdateStatus(
                    "Playback stopped for the tuner",
                    StatusKind.Information);
            }

            int deviceNumber =
                _audioInputMenuPresenter
                    .SelectedDeviceNumber;

            if (deviceNumber < 0)
            {
                _audioInputMenuPresenter.RefreshDevices();

                deviceNumber =
                    _audioInputMenuPresenter
                        .SelectedDeviceNumber;
            }

            if (deviceNumber < 0)
            {
                UpdateStatus(
                    "No audio input device is available",
                    StatusKind.Warning);

                MessageBox.Show(
                    "Connect or enable an audio input device, " +
                    "then choose Input > Refresh Devices.",
                    "Guitar Tuner",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            TunerWindow tunerWindow =
                new(
                    _audioInputService,
                    deviceNumber)
                {
                    Owner = this
                };

            tunerWindow.ShowDialog();
        }

        private void OpenTabExtractor_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_playbackSession.IsRunning)
            {
                _playbackSession.Stop();
                _referenceAudioPlayback.Pause();
                StopPerformanceInput();

                _practiceModeController.Reset(
                    Highway.GetSongPlaybackTime(0.0));

                UpdateStatus(
                    "Playback stopped for Tab Extractor",
                    StatusKind.Information);
            }

            TabExtractorWindow extractorWindow =
                new()
                {
                    Owner = this
                };

            if (extractorWindow.ShowDialog() == true &&
                extractorWindow.ExtractedSong is Song extractedSong)
            {
                LoadSongIntoTrainer(
                    extractedSong,
                    $"Loaded {extractedSong.Title} from Tab Extractor");
            }
        }

        private void OpenGuitarPro_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Open Guitar Pro File",
                Filter =
                    "Guitar Pro files (*.gp3;*.gp4;*.gp5;*.gpx;*.gp)|" +
                    "*.gp3;*.gp4;*.gp5;*.gpx;*.gp|" +
                    "All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                SongImportResult result =
                    _songImportCoordinator.Import(dialog.FileName);

                LoadSongIntoTrainer(
                    result.Song,
                    result.StatusMessage);

                MessageBox.Show(
                    result.InformationText,
                    "Imported Song Information",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                UpdateStatus(
                    "Unable to load Guitar Pro file",
                    StatusKind.Error);

                MessageBox.Show(
                    exception.Message,
                    "Guitar Pro Import",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void Exit_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }

        private void About_Click(
            object sender,
            RoutedEventArgs e)
        {
            MessageBox.Show(
                "Tab Trainer\n\nGuitar practice with your own tabs.",
                "About Tab Trainer",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void PracticeModeToggle_Checked(
            object sender,
            RoutedEventArgs e)
        {
            double activationSongTime =
                GetCurrentSongTime();

            _practiceModeController.Enable(
                activationSongTime);

            if (ReferenceAudioToggle.IsChecked == true)
            {
                ReferenceAudioToggle.IsChecked = false;
            }

            bool hasPracticeInput =
                _isPerformanceInputRunning ||
                !_playbackSession.IsRunning ||
                StartPerformanceInput();

            if (_isPerformanceInputRunning)
            {
                _referenceAudioPlayback.Pause();
            }

            UpdateStatus(
                hasPracticeInput
                    ? "Practice Mode enabled"
                    : "Practice Mode enabled — select an input device to score notes",
                hasPracticeInput
                    ? StatusKind.Information
                    : StatusKind.Warning);
        }

        private void PracticeModeToggle_Unchecked(
            object sender,
            RoutedEventArgs e)
        {
            _practiceModeController.Disable();

            if (_playbackSession.State ==
                PlaybackState.Paused)
            {
                _playbackSession.Resume();
                SynchronizeReferenceAudio(
                    forceSeek: true);
            }

            UpdateStatus(
                "Practice Mode disabled",
                StatusKind.Information);
        }

        private void ReferenceAudioToggle_Checked(
            object sender,
            RoutedEventArgs e)
        {
            if (_loadedSong is null)
            {
                return;
            }

            if (_playbackSession.IsRunning &&
                _isPerformanceInputRunning)
            {
                StopPerformanceInput();
            }

            SynchronizeReferenceAudio(
                forceSeek: true);

            UpdateStatus(
                _isReferenceAudioPrepared
                    ? "Guitar reference audio enabled"
                    : "Preparing guitar reference audio...",
                StatusKind.Information);
        }

        private void ReferenceAudioToggle_Unchecked(
            object sender,
            RoutedEventArgs e)
        {
            _referenceAudioPlayback.Pause();

            if (_loadedSong is null)
            {
                return;
            }

            UpdateStatus(
                _playbackSession.IsRunning
                    ? "Guitar reference audio muted — restart playback to resume scoring"
                    : "Guitar reference audio muted",
                StatusKind.Information);
        }

        private void SeekBackwardButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            SeekToSongTime(
                GetCurrentSongTime() - 5.0,
                announce: true);
        }

        private void SeekForwardButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            SeekToSongTime(
                GetCurrentSongTime() + 5.0,
                announce: true);
        }

        private void SetLoopStartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            SetLoopStart(
                GetCurrentSongTime());
        }

        private void SetLoopEndButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            SetLoopEnd(
                GetCurrentSongTime());
        }

        private void LoopToggle_Checked(
            object sender,
            RoutedEventArgs e)
        {
            _playbackLoopController.SetEnabled(
                true);

            if (!_playbackLoopController.IsEnabled)
            {
                LoopToggle.IsChecked = false;
                return;
            }

            UpdateLoopPresentation();

            UpdateStatus(
                "Loop enabled",
                StatusKind.Information);
        }

        private void LoopToggle_Unchecked(
            object sender,
            RoutedEventArgs e)
        {
            _playbackLoopController.SetEnabled(
                false);

            UpdateLoopPresentation();

            UpdateStatus(
                "Loop disabled",
                StatusKind.Information);
        }

        private void TabTimeline_SeekRequested(
            double songTimeSeconds)
        {
            SeekToSongTime(
                songTimeSeconds,
                announce: false);
        }

        private void TabTimeline_LoopStartRequested(
            double songTimeSeconds)
        {
            SetLoopStart(
                songTimeSeconds);
        }

        private void TabTimeline_LoopEndRequested(
            double songTimeSeconds)
        {
            SetLoopEnd(
                songTimeSeconds);
        }

        private void SetLoopStart(
            double songTimeSeconds)
        {
            if (!Highway.HasPlayableNotes)
            {
                return;
            }

            _playbackLoopController.SetStart(
                songTimeSeconds);

            UpdateLoopPresentation();

            UpdateStatus(
                $"Loop start set to " +
                $"{FormatPlaybackTime(_playbackLoopController.StartTimeSeconds)}",
                StatusKind.Information);
        }

        private void SetLoopEnd(
            double songTimeSeconds)
        {
            if (!Highway.HasPlayableNotes)
            {
                return;
            }

            _playbackLoopController.SetEnd(
                songTimeSeconds);

            UpdateLoopPresentation();

            UpdateStatus(
                $"Loop end set to " +
                $"{FormatPlaybackTime(_playbackLoopController.EndTimeSeconds)}",
                StatusKind.Information);
        }

        private void SeekToSongTime(
            double requestedSongTimeSeconds,
            bool announce)
        {
            if (!Highway.HasPlayableNotes)
            {
                return;
            }

            double songDurationSeconds =
                _playbackSession.Timeline
                    .DurationSeconds;

            double songTimeSeconds =
                Math.Clamp(
                    requestedSongTimeSeconds,
                    0.0,
                    songDurationSeconds);

            _playbackSession.Seek(
                Highway.GetPlaybackTime(
                    songTimeSeconds));

            SeekReferenceAudio(
                songTimeSeconds);

            Highway.SeekToSongTime(
                songTimeSeconds);

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(
                songTimeSeconds);

            TabTimeline.SetCurrentTime(
                songTimeSeconds);

            if (_playbackSession.State ==
                PlaybackState.Paused)
            {
                _playbackSession.Resume();
                SynchronizeReferenceAudio(
                    forceSeek: true);
            }

            if (announce)
            {
                UpdateStatus(
                    $"Moved to " +
                    $"{FormatPlaybackTime(songTimeSeconds)}",
                    StatusKind.Information);
            }
        }

        private void LoadSongIntoTrainer(
            Song song,
            string successMessage)
        {
            _loadedSong = song;
            Highway.LoadSong(song);

            _playbackSession.Reset();
            StopPerformanceInput();

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(0.0);

            _playbackLoopController.LoadSong(
                _playbackSession.Timeline.DurationSeconds);

            TabTimeline.LoadTimeline(
                _playbackSession.Timeline);

            TabTimeline.IsEnabled = Highway.HasPlayableNotes;
            LoopToggle.IsEnabled = Highway.HasPlayableNotes;
            LoopToggle.IsChecked = false;

            BeginReferenceAudioPreparation(song);

            UpdateLoopPresentation();

            if (!Highway.HasPlayableNotes)
            {
                UpdateStatus(
                    "The song contains no playable six-string guitar notes",
                    StatusKind.Warning);
                return;
            }

            Highway.ResetNote();
            UpdateStatus(
                successMessage,
                StatusKind.Success);
        }

        private void BeginReferenceAudioPreparation(
            Song song)
        {
            _referenceAudioRenderCancellation?.Cancel();
            _referenceAudioRenderCancellation?.Dispose();
            _referenceAudioRenderCancellation = null;

            _referenceAudioPlayback.Unload();
            _isReferenceAudioPrepared = false;
            ReferenceAudioToggle.IsEnabled = false;

            if (!Highway.HasPlayableNotes)
            {
                return;
            }

            CancellationTokenSource cancellation = new();
            _referenceAudioRenderCancellation = cancellation;

            _ = PrepareReferenceAudioAsync(
                song,
                cancellation);
        }

        private async Task PrepareReferenceAudioAsync(
            Song song,
            CancellationTokenSource cancellation)
        {
            try
            {
                byte[] waveData = await Task.Run(
                    () => GuitarTabPlaybackService.RenderWave(
                        song,
                        cancellation.Token),
                    cancellation.Token);

                cancellation.Token.ThrowIfCancellationRequested();

                if (_isClosing ||
                    !ReferenceEquals(
                        _referenceAudioRenderCancellation,
                        cancellation))
                {
                    return;
                }

                _referenceAudioPlayback.LoadWave(waveData);
                _isReferenceAudioPrepared = true;
                ReferenceAudioToggle.IsEnabled = true;

                SynchronizeReferenceAudio(
                    forceSeek: true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (_isClosing ||
                    !ReferenceEquals(
                        _referenceAudioRenderCancellation,
                        cancellation))
                {
                    return;
                }

                _isReferenceAudioPrepared = false;
                ReferenceAudioToggle.IsEnabled = false;

                UpdateStatus(
                    "Guitar reference audio could not be prepared: " +
                    exception.Message,
                    StatusKind.Warning);
            }
        }

        private void SeekReferenceAudio(
            double songTimeSeconds)
        {
            if (!_isReferenceAudioPrepared)
            {
                return;
            }

            _referenceAudioPlayback.Pause();
            _referenceAudioPlayback.PositionSeconds =
                songTimeSeconds;

            _lastReferenceSyncPlaybackTime =
                double.NegativeInfinity;

            SynchronizeReferenceAudio(
                forceSeek: true);
        }

        private void SynchronizeReferenceAudio(
            bool forceSeek)
        {
            bool isScoredPractice =
                _practiceModeController.IsEnabled &&
                _isPerformanceInputRunning;

            if (!_isReferenceAudioPrepared ||
                ReferenceAudioToggle.IsChecked != true ||
                isScoredPractice ||
                _playbackSession.State != PlaybackState.Playing)
            {
                _referenceAudioPlayback.Pause();
                return;
            }

            double playbackTimeSeconds =
                _playbackSession.CurrentTimeSeconds;

            double songTimeSeconds =
                Highway.GetSongPlaybackTime(
                    playbackTimeSeconds);

            if (songTimeSeconds < 0.0)
            {
                _referenceAudioPlayback.Pause();
                _referenceAudioPlayback.PositionSeconds = 0.0;
                return;
            }

            if (songTimeSeconds >=
                _referenceAudioPlayback.DurationSeconds - 0.01)
            {
                _referenceAudioPlayback.Pause();
                return;
            }

            bool shouldCheckDrift =
                forceSeek ||
                !_referenceAudioPlayback.IsPlaying ||
                playbackTimeSeconds -
                    _lastReferenceSyncPlaybackTime >= 1.0;

            if (shouldCheckDrift)
            {
                double driftSeconds = Math.Abs(
                    _referenceAudioPlayback.PositionSeconds -
                    songTimeSeconds);

                if (forceSeek || driftSeconds > 0.25)
                {
                    _referenceAudioPlayback.PositionSeconds =
                        songTimeSeconds;
                }

                _lastReferenceSyncPlaybackTime =
                    playbackTimeSeconds;
            }

            if (!_referenceAudioPlayback.IsPlaying)
            {
                _referenceAudioPlayback.Play();
            }
        }

        private double GetCurrentSongTime()
        {
            return Math.Clamp(
                Highway.GetSongPlaybackTime(
                    _playbackSession
                        .CurrentTimeSeconds),
                0.0,
                _playbackSession.Timeline
                    .DurationSeconds);
        }

        private void UpdateLoopPresentation()
        {
            TabTimeline.SetLoopRange(
                _playbackLoopController
                    .StartTimeSeconds,
                _playbackLoopController
                    .EndTimeSeconds,
                _playbackLoopController
                    .IsEnabled);
        }

        private static string FormatPlaybackTime(
            double timeSeconds)
        {
            TimeSpan time =
                TimeSpan.FromSeconds(
                    Math.Max(
                        0.0,
                        timeSeconds));

            return time.TotalHours >= 1.0
                ? time.ToString(@"h\:mm\:ss")
                : time.ToString(@"m\:ss");
        }

        private void UpdateStatus(
            string message,
            StatusKind kind)
        {
            StatusText.Text = message;

            StatusIndicator.Fill = kind switch
            {
                StatusKind.Ready => Brushes.YellowGreen,
                StatusKind.Listening => Brushes.DodgerBlue,
                StatusKind.Success => Brushes.LimeGreen,
                StatusKind.Information => Brushes.DeepSkyBlue,
                StatusKind.Warning => Brushes.Gold,
                StatusKind.Error => Brushes.OrangeRed,
                _ => Brushes.LightGray
            };
        }

        private bool StartPerformanceInput()
        {
            int deviceNumber =
                _audioInputMenuPresenter
                    .SelectedDeviceNumber;

            if (deviceNumber < 0)
            {
                _audioInputMenuPresenter.RefreshDevices();

                deviceNumber =
                    _audioInputMenuPresenter
                        .SelectedDeviceNumber;
            }

            if (deviceNumber < 0)
            {
                return false;
            }

            try
            {
                _performanceDetectionService.Start();
                _audioInputService.Start(deviceNumber);
                _isPerformanceInputRunning = true;

                return true;
            }
            catch
            {
                StopPerformanceInput();
                return false;
            }
        }

        private string GetPlaybackStartedMessage(
            bool isEvaluationActive)
        {
            if (ReferenceAudioToggle.IsChecked == true)
            {
                return _isReferenceAudioPrepared
                    ? "Playback started — real-guitar reference enabled"
                    : "Playback started — preparing real-guitar reference audio";
            }

            if (!isEvaluationActive)
            {
                return _practiceModeController.IsEnabled
                    ? "Playback started — Practice Mode needs an input device"
                    : "Playback started without input evaluation";
            }

            return _practiceModeController.IsEnabled
                ? "Practice Mode started — play each note or chord at the line"
                : "Playback started — listening for your guitar";
        }

        private void StopPerformanceInput()
        {
            _isPerformanceInputRunning = false;

            _audioInputService.Stop();
            _performanceDetectionService.Stop();
        }

        private void PerformanceDetectionService_DetectionAvailable(
            object? sender,
            DetectionFrame frame)
        {
            Dispatcher.BeginInvoke(
                new Action(
                    () =>
                    {
                        if (!_isPerformanceInputRunning ||
                            !_playbackSession.IsRunning)
                        {
                            return;
                        }

                        if (!frame.HasNotes)
                        {
                            _performanceEvaluator
                                .ObserveNoDetection();

                            return;
                        }

                        double songTimeSeconds =
                            Highway.GetSongPlaybackTime(
                                _playbackSession
                                    .CurrentTimeSeconds);

                        _performanceEvaluator
                            .EvaluateDetection(
                                _playbackSession.Timeline,
                                frame.Notes,
                                songTimeSeconds);

                        if (_playbackSession.State ==
                                PlaybackState.Paused &&
                            _practiceModeController
                                .TryCompleteWaitingNote())
                        {
                            _playbackSession.Resume();
                            SynchronizeReferenceAudio(
                                forceSeek: true);

                            UpdateStatus(
                                "Correct — continuing Practice Mode",
                                StatusKind.Success);
                        }
                        else if (_playbackSession.State ==
                                PlaybackState.Paused)
                        {
                            UpdatePracticeWaitStatus();
                        }
                    }));
        }

        private void UpdatePracticeWaitStatus()
        {
            SongNote[] remainingNotes =
                _practiceModeController
                    .WaitingNotes
                    .Where(
                        note =>
                            note.EvaluationState !=
                            NoteEvaluationState.Correct)
                    .ToArray();

            if (remainingNotes.Length == 0)
            {
                return;
            }

            if (remainingNotes.Length == 1)
            {
                SongNote note =
                    remainingNotes[0];

                UpdateStatus(
                    $"Practice Mode — play string " +
                    $"{note.StringNumber}, fret {note.Fret}",
                    StatusKind.Listening);

                return;
            }

            string chordTargets =
                string.Join(
                    " · ",
                    remainingNotes.Select(
                        note =>
                            $"S{note.StringNumber} F{note.Fret}"));

            UpdateStatus(
                $"Practice Mode — play chord: {chordTargets}",
                StatusKind.Listening);
        }

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            _isClosing = true;
            CompositionTarget.Rendering -= OnRendering;

            TabTimeline.SeekRequested -=
                TabTimeline_SeekRequested;

            TabTimeline.LoopStartRequested -=
                TabTimeline_LoopStartRequested;

            TabTimeline.LoopEndRequested -=
                TabTimeline_LoopEndRequested;

            _playbackSession.Stop();
            _referenceAudioRenderCancellation?.Cancel();
            _referenceAudioRenderCancellation?.Dispose();
            _referenceAudioRenderCancellation = null;
            _referenceAudioPlayback.Dispose();
            StopPerformanceInput();

            _performanceDetectionService.DetectionAvailable -=
                PerformanceDetectionService_DetectionAvailable;

            _performanceDetectionService.Dispose();
            _audioInputService.Dispose();
        }

        private enum StatusKind
        {
            Ready,
            Listening,
            Success,
            Information,
            Warning,
            Error
        }
    }
}
