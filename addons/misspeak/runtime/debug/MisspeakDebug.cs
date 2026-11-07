using System;
using System.Linq;
using System.Text;
using Godot;
using Misscore;

namespace Misspeak;

/// <summary>
/// Runtime half of the live-debug channel: where a runner's dialogue is, sent to the editor that has
/// the dialogue open. The bookkeeping — who watches what, and sending only what changed — is
/// <see cref="RunnerDebugChannel"/>'s; this says what the state of a dialogue is.
/// </summary>
public static class MisspeakDebug {
    public const string Prefix = "misspeak";

    static readonly RunnerDebugChannel Channel = new(Prefix, SourcePath, StateOf);

    public static void Register(DialogueRunner runner) => Channel.Register(runner);

    public static void Unregister(DialogueRunner runner) => Channel.Unregister(runner);

    public static void SendState(DialogueRunner runner) => Channel.SendState(runner);

    /// <summary>A stream that sends to wherever it is told instead of to the debugger. For tests.</summary>
    internal static RunnerDebugStream NewStream(Action<string, Godot.Collections.Array> send, Func<ulong> clock) => Channel.NewStream(send, clock);

    static string SourcePath(MissRunner runner) => (runner as DialogueRunner)?.Dialogue?.ResourcePath;

    /// <summary>
    /// The step the dialogue is at — empty while none is running — the line on show, what it is
    /// waiting for, the tick, and every wire taken since the player last did something, each as
    /// <c>step|port</c>.
    /// </summary>
    static RunnerDebugState? StateOf(MissRunner runner, int tick) {
        if (runner is not DialogueRunner { Instance: { } instance }) return null;

        var stepId = instance.Current?.Id ?? "";
        var lineId = instance.CurrentLine?.Id ?? "";
        var waiting = (int) instance.Waiting;
        string[] trail = [.. instance.Trail.Select(wire => $"{wire.Step}|{wire.Port}")];

        var frame = Encoding.UTF8.GetBytes($"{stepId}|{lineId}|{waiting}|{string.Join(",", trail)}");
        return new RunnerDebugState(frame, [stepId, lineId, waiting, tick, trail]);
    }
}
