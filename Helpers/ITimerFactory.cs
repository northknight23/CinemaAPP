using System;
using System.Windows.Threading;

namespace CinemaAPP.Helpers
{
    public interface IAppTimer
    {
        event EventHandler? Tick;
        void Start();
        void Stop();
    }

    public interface ITimerFactory
    {
        IAppTimer Create(TimeSpan interval);
    }

    public sealed class DispatcherTimerFactory : ITimerFactory
    {
        public static DispatcherTimerFactory Default { get; } = new();

        public IAppTimer Create(TimeSpan interval) => new AppDispatcherTimer(interval);

        private sealed class AppDispatcherTimer : IAppTimer
        {
            private readonly DispatcherTimer timer;

            public AppDispatcherTimer(TimeSpan interval)
            {
                timer = new DispatcherTimer { Interval = interval };
                timer.Tick += (s, e) => Tick?.Invoke(s, e);
            }

            public event EventHandler? Tick;
            public void Start() => timer.Start();
            public void Stop() => timer.Stop();
        }
    }
}
