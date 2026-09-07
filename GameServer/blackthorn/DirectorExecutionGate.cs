using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Blackthorn.GS;

/// <summary>
/// One synchronization boundary per director owner. Game-loop phases have barriers,
/// but clients, timers and combat notifications can converge on an owner within a phase.
/// Nested helpers use the monitor's inexpensive reentrant path.
/// Never hold an NPC gate while acquiring a player's gate.
/// </summary>
internal sealed class DirectorExecutionGate
{
    private static readonly ConditionalWeakTable<object, DirectorExecutionGate> Owners = new();
    private readonly object _sync = new();

    internal static DirectorExecutionGate For(object owner) => Owners.GetOrCreateValue(owner);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Scope Enter()
    {
        Monitor.Enter(_sync);
        return new Scope(_sync);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryEnter(out Scope scope)
    {
        scope = default;
        if (!Monitor.TryEnter(_sync)) return false;
        scope = new Scope(_sync);
        return true;
    }

    internal readonly ref struct Scope
    {
        private readonly object _sync;
        internal Scope(object sync) => _sync = sync;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose()
        {
            if (_sync != null) Monitor.Exit(_sync);
        }
    }
}
