// Unity's Awaitable on IL2CPP. RETUBED-Coop writes `async Awaitable` methods (some override the game's level
// generator) and awaits the game's Awaitables. Neither compiles against the wrappers: Awaitable there isn't
// task-like and its awaiter takes an Il2CppSystem.Action. The converter turns
//     async Awaitable<T> M(..) { body }     into   Awaitable<T> M(..) => CoopAsync.Run<T>(async () => { body });
//     await gameAwaitable                    into   await CoopAsync.Wait(gameAwaitable)
// Continuations go back to the main thread through MainThread (pumped every frame), as Unity's own context does.
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public static class CoopAsync
{
    public static Awaitable Run(Func<Task> body)
    {
        var done = new AwaitableCompletionSource();
        Start(body, t => { if (t.IsFaulted) CoopCompat.Log?.LogError(t.Exception); done.SetResult(); });
        return done.Awaitable;
    }

    public static Awaitable<T> Run<T>(Func<Task<T>> body)
    {
        var done = new AwaitableCompletionSource<T>();
        Start(body, t =>
        {
            if (t.IsFaulted) { CoopCompat.Log?.LogError(t.Exception); done.SetException(new Il2CppSystem.Exception(t.Exception.InnerException?.Message ?? "failed")); }
            else if (t.IsCanceled) done.SetException(new Il2CppSystem.OperationCanceledException());
            else { var r = t.Result; done.SetResult(ref r); }
        });
        return done.Awaitable;
    }

    static void Start<TT>(Func<TT> body, Action<TT> finish) where TT : Task
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(MainThread.Context);
        try
        {
            var task = body();
            task.ContinueWith(t => finish((TT)t), CancellationToken.None, TaskContinuationOptions.None, MainThread.Scheduler);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    public static Task Wait(Awaitable a)
    {
        if (a == null) return Task.CompletedTask;
        var aw = a.GetAwaiter();
        if (aw.IsCompleted) { aw.GetResult(); return Task.CompletedTask; }
        var tcs = new TaskCompletionSource();
        aw.OnCompleted((Il2CppSystem.Action)(Action)(() =>
        {
            try { aw.GetResult(); tcs.SetResult(); }
            catch (OperationCanceledException) { tcs.SetCanceled(); }
            catch (Exception e) { tcs.SetException(e); }
        }));
        return tcs.Task;
    }

    public static Task<T> Wait<T>(Awaitable<T> a)
    {
        var aw = a.GetAwaiter();
        if (aw.IsCompleted) return Task.FromResult(aw.GetResult());
        var tcs = new TaskCompletionSource<T>();
        aw.OnCompleted((Il2CppSystem.Action)(Action)(() =>
        {
            try { tcs.SetResult(aw.GetResult()); }
            catch (OperationCanceledException) { tcs.SetCanceled(); }
            catch (Exception e) { tcs.SetException(e); }
        }));
        return tcs.Task;
    }
}

/// The managed side's main-thread context: posts run in CoopPump.Update.
public sealed class MainThread : SynchronizationContext
{
    public static readonly MainThread Context = new();
    public static TaskScheduler Scheduler { get; private set; }
    static readonly ConcurrentQueue<(SendOrPostCallback, object)> queue = new();
    static int mainId;

    internal static void Install()
    {
        mainId = Environment.CurrentManagedThreadId;
        var previous = Current;
        SetSynchronizationContext(Context);
        Scheduler = TaskScheduler.FromCurrentSynchronizationContext();
        SetSynchronizationContext(previous);
    }

    public override void Post(SendOrPostCallback d, object state) => queue.Enqueue((d, state));
    public override void Send(SendOrPostCallback d, object state)
    {
        if (Environment.CurrentManagedThreadId == mainId) d(state);
        else { using var ev = new ManualResetEventSlim(); Post(s => { d(s); ev.Set(); }, state); ev.Wait(); }
    }

    internal static void Pump()
    {
        var previous = Current;
        SetSynchronizationContext(Context);
        try
        {
            for (int n = queue.Count; n > 0 && queue.TryDequeue(out var w); n--)
                try { w.Item1(w.Item2); } catch (Exception e) { CoopCompat.Log?.LogError(e); }
        }
        finally { SetSynchronizationContext(previous); }
    }
}

public sealed class CoopPump : MonoBehaviour
{
    public CoopPump(IntPtr ptr) : base(ptr) { }
    void Update() => MainThread.Pump();
}
