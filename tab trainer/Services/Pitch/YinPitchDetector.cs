using System;

namespace tab_trainer.Services.Pitch
{
    /// <summary>
    /// Implements the core YIN pitch detection algorithm.
    /// </summary>
    public sealed class YinPitchDetector
    {
        private readonly double[] _difference;
        private readonly double[] _cumulativeMean;

        public YinPitchDetector(int bufferSize)
        {
            if (bufferSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(bufferSize));

            BufferSize = bufferSize;

            int halfSize = bufferSize / 2;

            _difference = new double[halfSize];
            _cumulativeMean = new double[halfSize];
        }

        public int BufferSize { get; }

        public double Threshold { get; set; } = 0.10;

        public double MinimumFrequency { get; set; } = 70.0;

        public double MaximumFrequency { get; set; } = 1000.0;

        public PitchDetectionResult DetectPitch(
     float[] samples,
     int sampleRate)
        {
            if (samples is null)
                throw new ArgumentNullException(nameof(samples));

            if (sampleRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(sampleRate));

            if (samples.Length < BufferSize)
                return PitchDetectionResult.NoPitch;

            CalculateDifference(samples);

            CalculateCumulativeMean();

            int tau = FindTau(sampleRate);

            if (tau < 0)
                return PitchDetectionResult.NoPitch;


            double refinedTau = RefineTau(tau);

            if (refinedTau <= 0.0)
                return PitchDetectionResult.NoPitch;

            double frequency =
                sampleRate / refinedTau;

            if (frequency < MinimumFrequency ||
                frequency > MaximumFrequency)
            {
                return PitchDetectionResult.NoPitch;
            }

            double confidence =
    1.0 - _cumulativeMean[tau];

            confidence = Math.Clamp(
                confidence,
                0.0,
                1.0);

            return new PitchDetectionResult(
                true,
                frequency,
                confidence,
                refinedTau);
        }

        /// <summary>
        /// Calculates the YIN difference function.
        /// </summary>
        private void CalculateDifference(float[] samples)
        {
            int halfSize = _difference.Length;

            Array.Clear(_difference);

            for (int tau = 0; tau < halfSize; tau++)
            {
                double sum = 0.0;

                for (int i = 0; i < halfSize; i++)
                {
                    double delta =
                        samples[i] -
                        samples[i + tau];

                    sum += delta * delta;
                }

                _difference[tau] = sum;
            }
        }

        /// <summary>
        /// Calculates the cumulative mean normalized difference.
        /// </summary>
        private void CalculateCumulativeMean()
        {
            _cumulativeMean[0] = 1.0;

            double runningSum = 0.0;

            for (int tau = 1;
                 tau < _difference.Length;
                 tau++)
            {
                runningSum += _difference[tau];

                if (runningSum == 0)
                {
                    _cumulativeMean[tau] = 1.0;
                }
                else
                {
                    _cumulativeMean[tau] =
                        _difference[tau] *
                        tau /
                        runningSum;
                }
            }
        }

        /// <summary>
        /// Finds the first suitable period candidate below the threshold.
        /// </summary>
        private int FindTau(int sampleRate)
        {
            int minimumTau =
                (int)Math.Floor(
                    sampleRate /
                    MaximumFrequency);

            int maximumTau =
                (int)Math.Ceiling(
                    sampleRate /
                    MinimumFrequency);

            minimumTau = Math.Max(
                minimumTau,
                2);

            maximumTau = Math.Min(
                maximumTau,
                _cumulativeMean.Length - 2);

            for (int tau = minimumTau;
                 tau <= maximumTau;
                 tau++)
            {
                if (_cumulativeMean[tau] >= Threshold)
                    continue;

                while (tau + 1 <= maximumTau &&
                       _cumulativeMean[tau + 1] <
                       _cumulativeMean[tau])
                {
                    tau++;
                }

                return tau;
            }

            return -1;
        }

        /// <summary>
        /// Refines an integer period estimate using parabolic interpolation.
        /// </summary>
        private double RefineTau(int tau)
        {
            if (tau <= 0 ||
                tau >= _cumulativeMean.Length - 1)
            {
                return tau;
            }

            double previous = _cumulativeMean[tau - 1];
            double current = _cumulativeMean[tau];
            double next = _cumulativeMean[tau + 1];

            double denominator =
                previous -
                (2.0 * current) +
                next;

            if (Math.Abs(denominator) < 1e-10)
                return tau;

            double offset =
                0.5 *
                (previous - next) /
                denominator;

            return tau + offset;
        }
    }
}