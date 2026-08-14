using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using tab_trainer.Models;
using tab_trainer.Playback;

namespace tab_trainer.Controls
{
    /// <summary>
    /// Draws a compact six-string tablature overview and translates pointer
    /// gestures into seek and loop-boundary requests.
    /// </summary>
    public sealed class TabTimelineControl : FrameworkElement
    {
        private const double HeaderHeight = 24.0;
        private const double PlotLeft = 28.0;
        private const double PlotRight = 10.0;
        private const double PlotTop = 34.0;
        private const double PlotBottom = 12.0;
        private const double LoopMarkerHitWidth = 9.0;
        private const double MinimumRenderedNoteSpacing = 13.0;

        private static readonly string[] StringLabels =
            { "e", "B", "G", "D", "A", "E" };

        private readonly Typeface _regularTypeface =
            new("Segoe UI");

        private readonly Typeface _semiboldTypeface =
            new("Segoe UI Semibold");

        private IReadOnlyList<SongNote> _notes =
            Array.Empty<SongNote>();

        private double _durationSeconds;
        private double _currentTimeSeconds;
        private double _loopStartSeconds;
        private double _loopEndSeconds;
        private bool _isLoopEnabled;
        private DragTarget _dragTarget;
        private DrawingGroup? _staticDrawing;

        public TabTimelineControl()
        {
            ClipToBounds = true;
            Cursor = Cursors.Hand;
            Focusable = true;

            ToolTip =
                "Drag the green line to scrub. Drag either red line " +
                "to set the loop range.";
        }

        public event Action<double>? SeekRequested;

        public event Action<double>? LoopStartRequested;

        public event Action<double>? LoopEndRequested;

        public void LoadTimeline(
            PlaybackTimeline timeline)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);

            _notes = timeline.Notes;
            _durationSeconds =
                timeline.DurationSeconds;
            _currentTimeSeconds = 0.0;
            _loopStartSeconds = 0.0;
            _loopEndSeconds =
                _durationSeconds;
            _isLoopEnabled = false;
            _staticDrawing = null;

            InvalidateVisual();
        }

        public void SetCurrentTime(
            double songTimeSeconds)
        {
            double clampedTime =
                ClampSongTime(
                    songTimeSeconds);

            if (Math.Abs(
                    _currentTimeSeconds -
                    clampedTime) < 0.001)
            {
                return;
            }

            _currentTimeSeconds =
                clampedTime;

            InvalidateVisual();
        }

        public void SetLoopRange(
            double startTimeSeconds,
            double endTimeSeconds,
            bool isEnabled)
        {
            _loopStartSeconds =
                ClampSongTime(
                    startTimeSeconds);

            _loopEndSeconds =
                ClampSongTime(
                    endTimeSeconds);

            _isLoopEnabled =
                isEnabled;

            InvalidateVisual();
        }

        protected override Size MeasureOverride(
            Size availableSize)
        {
            double width =
                double.IsInfinity(
                    availableSize.Width)
                    ? 640.0
                    : availableSize.Width;

            return new Size(
                Math.Max(
                    width,
                    240.0),
                136.0);
        }

        protected override void OnRender(
            DrawingContext drawingContext)
        {
            base.OnRender(
                drawingContext);

            EnsureStaticDrawing();

            drawingContext.DrawDrawing(
                _staticDrawing);

            DrawCurrentTime(
                drawingContext);

            Rect plotBounds =
                GetPlotBounds();

            if (plotBounds.Width <= 0.0 ||
                plotBounds.Height <= 0.0)
            {
                return;
            }

            drawingContext.PushClip(
                new RectangleGeometry(
                    plotBounds));

            DrawLoopRange(
                drawingContext,
                plotBounds);

            DrawPositionMarkers(
                drawingContext,
                plotBounds);

            drawingContext.Pop();
        }

        protected override void OnRenderSizeChanged(
            SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(
                sizeInfo);

            _staticDrawing = null;
        }

        private void EnsureStaticDrawing()
        {
            if (_staticDrawing is not null)
            {
                return;
            }

            DrawingGroup staticDrawing =
                new();

            using (DrawingContext drawingContext =
                   staticDrawing.Open())
            {
                DrawStaticContent(
                    drawingContext);
            }

            _staticDrawing =
                staticDrawing;
        }

        private void DrawStaticContent(
            DrawingContext drawingContext)
        {

            Rect bounds =
                new(
                    0.5,
                    0.5,
                    Math.Max(
                        ActualWidth - 1.0,
                        0.0),
                    Math.Max(
                        ActualHeight - 1.0,
                        0.0));

            drawingContext.DrawRoundedRectangle(
                new SolidColorBrush(
                    Color.FromRgb(
                        27,
                        31,
                        38)),
                new Pen(
                    new SolidColorBrush(
                        Color.FromRgb(
                            62,
                            68,
                            79)),
                    1.0),
                bounds,
                7.0,
                7.0);

            DrawStaticHeader(
                drawingContext);

            Rect plotBounds =
                GetPlotBounds();

            if (plotBounds.Width <= 0.0 ||
                plotBounds.Height <= 0.0)
            {
                return;
            }

            drawingContext.PushClip(
                new RectangleGeometry(
                    plotBounds));

            DrawTimeGrid(
                drawingContext,
                plotBounds);

            DrawStrings(
                drawingContext,
                plotBounds);

            DrawNotes(
                drawingContext,
                plotBounds);

            drawingContext.Pop();
        }

        protected override void OnMouseLeftButtonDown(
            MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            if (!IsEnabled ||
                _durationSeconds <= 0.0)
            {
                return;
            }

            Focus();
            CaptureMouse();

            Point pointerPosition =
                e.GetPosition(this);

            Rect plotBounds =
                GetPlotBounds();

            double loopStartX =
                TimeToX(
                    _loopStartSeconds,
                    plotBounds);

            double loopEndX =
                TimeToX(
                    _loopEndSeconds,
                    plotBounds);

            if (Math.Abs(
                    pointerPosition.X -
                    loopStartX) <=
                LoopMarkerHitWidth)
            {
                _dragTarget =
                    DragTarget.LoopStart;
            }
            else if (Math.Abs(
                         pointerPosition.X -
                         loopEndX) <=
                     LoopMarkerHitWidth)
            {
                _dragTarget =
                    DragTarget.LoopEnd;
            }
            else
            {
                _dragTarget =
                    DragTarget.Playhead;
            }

            ApplyPointerPosition(
                pointerPosition,
                plotBounds);

            e.Handled = true;
        }

        protected override void OnMouseMove(
            MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragTarget == DragTarget.None ||
                e.LeftButton !=
                MouseButtonState.Pressed)
            {
                return;
            }

            ApplyPointerPosition(
                e.GetPosition(this),
                GetPlotBounds());

            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(
            MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);

            if (_dragTarget == DragTarget.None)
            {
                return;
            }

            ApplyPointerPosition(
                e.GetPosition(this),
                GetPlotBounds());

            _dragTarget = DragTarget.None;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(
            MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _dragTarget = DragTarget.None;
        }

        private void DrawStaticHeader(
            DrawingContext drawingContext)
        {
            double pixelsPerDip =
                VisualTreeHelper.GetDpi(this)
                    .PixelsPerDip;

            FormattedText title =
                CreateText(
                    "TAB TIMELINE",
                    11.0,
                    Brushes.White,
                    _semiboldTypeface,
                    pixelsPerDip);

            drawingContext.DrawText(
                title,
                new Point(
                    10.0,
                    (HeaderHeight -
                     title.Height) / 2.0));

            drawingContext.DrawLine(
                new Pen(
                    new SolidColorBrush(
                        Color.FromRgb(
                            52,
                            57,
                            67)),
                    1.0),
                new Point(
                    0.0,
                    HeaderHeight),
                new Point(
                    ActualWidth,
                    HeaderHeight));
        }

        private void DrawCurrentTime(
            DrawingContext drawingContext)
        {
            double pixelsPerDip =
                VisualTreeHelper.GetDpi(this)
                    .PixelsPerDip;

            string timeText =
                $"{FormatTime(_currentTimeSeconds)} / " +
                $"{FormatTime(_durationSeconds)}";

            FormattedText time =
                CreateText(
                    timeText,
                    11.0,
                    new SolidColorBrush(
                        Color.FromRgb(
                            183,
                            191,
                            203)),
                    _regularTypeface,
                    pixelsPerDip);

            drawingContext.DrawText(
                time,
                new Point(
                    Math.Max(
                        10.0,
                        ActualWidth -
                        time.Width -
                        10.0),
                    (HeaderHeight -
                     time.Height) / 2.0));
        }

        private void DrawTimeGrid(
            DrawingContext drawingContext,
            Rect plotBounds)
        {
            Pen gridPen =
                new(
                    new SolidColorBrush(
                        Color.FromArgb(
                            48,
                            154,
                            164,
                            179)),
                    1.0);

            for (int division = 0;
                 division <= 10;
                 division++)
            {
                double x =
                    plotBounds.Left +
                    (plotBounds.Width *
                     division / 10.0);

                drawingContext.DrawLine(
                    gridPen,
                    new Point(
                        x,
                        plotBounds.Top),
                    new Point(
                        x,
                        plotBounds.Bottom));
            }
        }

        private void DrawStrings(
            DrawingContext drawingContext,
            Rect plotBounds)
        {
            double pixelsPerDip =
                VisualTreeHelper.GetDpi(this)
                    .PixelsPerDip;

            Pen stringPen =
                new(
                    new SolidColorBrush(
                        Color.FromRgb(
                            139,
                            146,
                            158)),
                    1.0);

            for (int stringIndex = 0;
                 stringIndex < 6;
                 stringIndex++)
            {
                double y =
                    GetStringY(
                        stringIndex + 1,
                        plotBounds);

                drawingContext.DrawLine(
                    stringPen,
                    new Point(
                        plotBounds.Left,
                        y),
                    new Point(
                        plotBounds.Right,
                        y));

                FormattedText label =
                    CreateText(
                        StringLabels[stringIndex],
                        10.0,
                        new SolidColorBrush(
                            Color.FromRgb(
                                198,
                                204,
                                214)),
                        _semiboldTypeface,
                        pixelsPerDip);

                drawingContext.DrawText(
                    label,
                    new Point(
                        10.0,
                        y -
                        (label.Height / 2.0)));
            }
        }

        private void DrawLoopRange(
            DrawingContext drawingContext,
            Rect plotBounds)
        {
            if (_durationSeconds <= 0.0)
            {
                return;
            }

            double startX =
                TimeToX(
                    _loopStartSeconds,
                    plotBounds);

            double endX =
                TimeToX(
                    _loopEndSeconds,
                    plotBounds);

            byte alpha =
                _isLoopEnabled
                    ? (byte)42
                    : (byte)18;

            drawingContext.DrawRectangle(
                new SolidColorBrush(
                    Color.FromArgb(
                        alpha,
                        255,
                        76,
                        82)),
                null,
                new Rect(
                    Math.Min(startX, endX),
                    plotBounds.Top,
                    Math.Abs(endX - startX),
                    plotBounds.Height));
        }

        private void DrawNotes(
            DrawingContext drawingContext,
            Rect plotBounds)
        {
            if (_durationSeconds <= 0.0)
            {
                return;
            }

            double pixelsPerDip =
                VisualTreeHelper.GetDpi(this)
                    .PixelsPerDip;

            double[] lastRenderedX =
                { double.NegativeInfinity,
                  double.NegativeInfinity,
                  double.NegativeInfinity,
                  double.NegativeInfinity,
                  double.NegativeInfinity,
                  double.NegativeInfinity };

            Brush noteBackground =
                new SolidColorBrush(
                    Color.FromRgb(
                        31,
                        37,
                        46));

            Brush noteForeground =
                new SolidColorBrush(
                    Color.FromRgb(
                        238,
                        241,
                        246));

            foreach (SongNote note in _notes)
            {
                if (note.StringNumber < 1 ||
                    note.StringNumber > 6)
                {
                    continue;
                }

                double x =
                    TimeToX(
                        note.StartTimeSeconds,
                        plotBounds);

                int stringIndex =
                    note.StringNumber - 1;

                if (x -
                    lastRenderedX[stringIndex] <
                    MinimumRenderedNoteSpacing)
                {
                    continue;
                }

                lastRenderedX[stringIndex] = x;

                FormattedText fretText =
                    CreateText(
                        note.Fret.ToString(
                            CultureInfo.InvariantCulture),
                        9.0,
                        noteForeground,
                        _semiboldTypeface,
                        pixelsPerDip);

                double y =
                    GetStringY(
                        note.StringNumber,
                        plotBounds);

                Rect noteBounds =
                    new(
                        x -
                        (fretText.Width / 2.0) -
                        2.5,
                        y -
                        (fretText.Height / 2.0),
                        fretText.Width + 5.0,
                        fretText.Height);

                drawingContext.DrawRoundedRectangle(
                    noteBackground,
                    null,
                    noteBounds,
                    2.0,
                    2.0);

                drawingContext.DrawText(
                    fretText,
                    new Point(
                        x -
                        (fretText.Width / 2.0),
                        y -
                        (fretText.Height / 2.0)));
            }
        }

        private void DrawPositionMarkers(
            DrawingContext drawingContext,
            Rect plotBounds)
        {
            double loopStartX =
                TimeToX(
                    _loopStartSeconds,
                    plotBounds);

            double loopEndX =
                TimeToX(
                    _loopEndSeconds,
                    plotBounds);

            Brush loopBrush =
                new SolidColorBrush(
                    Color.FromRgb(
                        255,
                        76,
                        82));

            double loopThickness =
                _isLoopEnabled
                    ? 3.0
                    : 2.0;

            Pen loopPen =
                new(
                    loopBrush,
                    loopThickness);

            drawingContext.DrawLine(
                loopPen,
                new Point(
                    loopStartX,
                    plotBounds.Top),
                new Point(
                    loopStartX,
                    plotBounds.Bottom));

            drawingContext.DrawLine(
                loopPen,
                new Point(
                    loopEndX,
                    plotBounds.Top),
                new Point(
                    loopEndX,
                    plotBounds.Bottom));

            DrawLoopHandle(
                drawingContext,
                loopStartX,
                plotBounds.Top,
                loopBrush,
                pointsRight: true);

            DrawLoopHandle(
                drawingContext,
                loopEndX,
                plotBounds.Top,
                loopBrush,
                pointsRight: false);

            double playheadX =
                TimeToX(
                    _currentTimeSeconds,
                    plotBounds);

            Pen playheadPen =
                new(
                    new SolidColorBrush(
                        Color.FromRgb(
                            67,
                            209,
                            122)),
                    3.0);

            drawingContext.DrawLine(
                playheadPen,
                new Point(
                    playheadX,
                    plotBounds.Top - 3.0),
                new Point(
                    playheadX,
                    plotBounds.Bottom + 1.0));
        }

        private static void DrawLoopHandle(
            DrawingContext drawingContext,
            double x,
            double top,
            Brush brush,
            bool pointsRight)
        {
            double direction =
                pointsRight
                    ? 1.0
                    : -1.0;

            StreamGeometry geometry =
                new();

            using (StreamGeometryContext context =
                   geometry.Open())
            {
                context.BeginFigure(
                    new Point(
                        x,
                        top),
                    isFilled: true,
                    isClosed: true);

                context.LineTo(
                    new Point(
                        x +
                        (direction * 8.0),
                        top),
                    isStroked: true,
                    isSmoothJoin: false);

                context.LineTo(
                    new Point(
                        x,
                        top + 8.0),
                    isStroked: true,
                    isSmoothJoin: false);
            }

            geometry.Freeze();

            drawingContext.DrawGeometry(
                brush,
                null,
                geometry);
        }

        private void ApplyPointerPosition(
            Point pointerPosition,
            Rect plotBounds)
        {
            double songTimeSeconds =
                XToTime(
                    pointerPosition.X,
                    plotBounds);

            switch (_dragTarget)
            {
                case DragTarget.LoopStart:
                    LoopStartRequested?.Invoke(
                        songTimeSeconds);
                    break;

                case DragTarget.LoopEnd:
                    LoopEndRequested?.Invoke(
                        songTimeSeconds);
                    break;

                case DragTarget.Playhead:
                    _currentTimeSeconds =
                        songTimeSeconds;

                    InvalidateVisual();

                    SeekRequested?.Invoke(
                        songTimeSeconds);
                    break;
            }
        }

        private Rect GetPlotBounds()
        {
            return new Rect(
                PlotLeft,
                PlotTop,
                Math.Max(
                    ActualWidth -
                    PlotLeft -
                    PlotRight,
                    0.0),
                Math.Max(
                    ActualHeight -
                    PlotTop -
                    PlotBottom,
                    0.0));
        }

        private double TimeToX(
            double songTimeSeconds,
            Rect plotBounds)
        {
            if (_durationSeconds <= 0.0)
            {
                return plotBounds.Left;
            }

            return plotBounds.Left +
                   (ClampSongTime(songTimeSeconds) /
                    _durationSeconds *
                    plotBounds.Width);
        }

        private double XToTime(
            double x,
            Rect plotBounds)
        {
            if (_durationSeconds <= 0.0 ||
                plotBounds.Width <= 0.0)
            {
                return 0.0;
            }

            double ratio =
                Math.Clamp(
                    (x - plotBounds.Left) /
                    plotBounds.Width,
                    0.0,
                    1.0);

            return ratio *
                   _durationSeconds;
        }

        private double ClampSongTime(
            double songTimeSeconds)
        {
            return Math.Clamp(
                songTimeSeconds,
                0.0,
                _durationSeconds);
        }

        private static double GetStringY(
            int stringNumber,
            Rect plotBounds)
        {
            double stringSpacing =
                plotBounds.Height / 6.0;

            return plotBounds.Top +
                   ((stringNumber - 0.5) *
                    stringSpacing);
        }

        private static FormattedText CreateText(
            string text,
            double fontSize,
            Brush foreground,
            Typeface typeface,
            double pixelsPerDip)
        {
            return new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                foreground,
                pixelsPerDip);
        }

        private static string FormatTime(
            double timeSeconds)
        {
            TimeSpan time =
                TimeSpan.FromSeconds(
                    Math.Max(
                        0.0,
                        timeSeconds));

            return time.TotalHours >= 1.0
                ? time.ToString(
                    @"h\:mm\:ss",
                    CultureInfo.InvariantCulture)
                : time.ToString(
                    @"m\:ss",
                    CultureInfo.InvariantCulture);
        }

        private enum DragTarget
        {
            None,
            Playhead,
            LoopStart,
            LoopEnd
        }
    }
}
