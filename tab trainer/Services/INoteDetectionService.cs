using System;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    public interface INoteDetectionService
    {
        event EventHandler<DetectionFrame>?
            DetectionAvailable;

        bool IsRunning { get; }

        void Start();

        void Stop();

        void ProcessSamples(
            ReadOnlySpan<float> samples);
    }
}