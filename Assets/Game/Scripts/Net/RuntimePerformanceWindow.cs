using System;
using Unity.Profiling;

namespace Game.Net
{
    public readonly struct RuntimePerformanceSample
    {
        public readonly double Fps;
        public readonly double MainThreadMs;
        public readonly double GcBytesPerFrame;

        public RuntimePerformanceSample(double fps, double mainThreadMs, double gcBytesPerFrame)
        {
            Fps = fps;
            MainThreadMs = mainThreadMs;
            GcBytesPerFrame = gcBytesPerFrame;
        }

        public static RuntimePerformanceSample Unavailable => new(double.NaN, double.NaN, double.NaN);
    }

    public sealed class RuntimePerformanceWindow : IDisposable
    {
        private ProfilerRecorder _cpu;
        private ProfilerRecorder _gc;
        private double _seconds;
        private long _cpuNanoseconds;
        private long _gcBytes;
        private int _frames;
        private int _cpuFrames;
        private int _gcFrames;

        public RuntimePerformanceWindow()
        {
            _cpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            _gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        }

        public void SampleFrame(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                return;
            }

            _frames++;
            _seconds += seconds;
            if (_cpu.Valid && _cpu.Count > 0)
            {
                _cpuNanoseconds += _cpu.LastValue;
                _cpuFrames++;
            }

            if (_gc.Valid && _gc.Count > 0)
            {
                _gcBytes += _gc.LastValue;
                _gcFrames++;
            }
        }

        public RuntimePerformanceSample Take()
        {
            double fps = _seconds > 0 ? _frames / _seconds : double.NaN;
            double cpu = _cpuFrames > 0 ? _cpuNanoseconds / (1000000.0 * _cpuFrames) : double.NaN;
            double gc = _gcFrames > 0 ? _gcBytes / (double)_gcFrames : double.NaN;
            Clear();
            return new RuntimePerformanceSample(fps, cpu, gc);
        }

        public void Clear()
        {
            _seconds = 0;
            _frames = 0;
            _cpuNanoseconds = 0;
            _gcBytes = 0;
            _cpuFrames = 0;
            _gcFrames = 0;
        }

        public void Dispose()
        {
            _cpu.Dispose();
            _gc.Dispose();
        }
    }
}
