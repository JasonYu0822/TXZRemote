using System.Security.Cryptography;
using System.Text;

namespace TXZRemote.Platform.SingleInstance;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string ProductKey = "TXZRemote.App";
    private readonly Mutex mutex;
    private readonly EventWaitHandle? activationEvent;
    private RegisteredWaitHandle? registration;
    private bool disposed;

    private SingleInstanceGuard(
        Mutex mutex,
        bool isPrimary,
        EventWaitHandle? activationEvent,
        RegisteredWaitHandle? registration)
    {
        this.mutex = mutex;
        IsPrimary = isPrimary;
        this.activationEvent = activationEvent;
        this.registration = registration;
    }

    public bool IsPrimary { get; }

    public event EventHandler? ActivationRequested;

    public static SingleInstanceGuard Acquire()
    {
        var suffix = HashSuffix($"{Environment.UserDomainName}\\{Environment.UserName}");
        var mutexName = $"Local\\{ProductKey}.{suffix}.mutex";
        var eventName = $"Local\\{ProductKey}.{suffix}.activate";
        var mutex = new Mutex(initiallyOwned: false, mutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(eventName);
                existing.Set();
            }
            catch
            {
            }

            return new SingleInstanceGuard(mutex, false, null, null);
        }

        EventWaitHandle? activationEvent = null;
        for (var attempt = 0; attempt < 5 && activationEvent is null; attempt += 1)
        {
            try
            {
                activationEvent = new EventWaitHandle(
                    false,
                    EventResetMode.AutoReset,
                    eventName,
                    out _);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        if (activationEvent is null)
        {
            return new SingleInstanceGuard(mutex, true, null, null);
        }

        var guard = new SingleInstanceGuard(mutex, true, activationEvent, null);
        guard.registration = ThreadPool.RegisterWaitForSingleObject(
            activationEvent,
            (_, _) => guard.ActivationRequested?.Invoke(guard, EventArgs.Empty),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
        return guard;
    }

    private static string HashSuffix(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        registration?.Unregister(null);
        activationEvent?.Dispose();
        if (IsPrimary)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch
            {
            }
        }

        mutex.Dispose();
    }
}
