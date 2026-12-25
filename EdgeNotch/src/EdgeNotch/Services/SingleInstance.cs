using System;
using System.Threading;

namespace EdgeNotch.Services
{
    /// <summary>Named-mutex guard so only one EdgeNotch runs per user session.</summary>
    public sealed class SingleInstance : IDisposable
    {
        private readonly Mutex _mutex;
        public bool IsFirstInstance { get; }

        public SingleInstance(string name)
        {
            _mutex = new Mutex(initiallyOwned: true, name, out bool created);
            IsFirstInstance = created;
        }

        public void Dispose()
        {
            try { if (IsFirstInstance) _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
        }
    }
}
