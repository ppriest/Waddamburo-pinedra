namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// The register file and operand stack of one AVM1 execution, reused: every frame action and enter-frame handler
/// used to allocate a fresh 256-entry register array and stack, most of a song select tick's garbage. Registers and
/// the stack live only for their execution (AVM1 closures capture scopes, not registers), so a nested call rents its
/// own and each goes back when its execution ends. One for each thread, passed along with the stack: finding a thread's
/// own takes a call each time.
/// </summary>
internal sealed class Avm1ScratchPool
{
    [ThreadStatic] private static Avm1ScratchPool? s_current;

    public static Avm1ScratchPool Current => s_current ??= new();

    // One pool per register count (each script's register file is sized to what it references).
    private readonly Stack<Avm1Value[]>?[] _registers = new Stack<Avm1Value[]>?[257]; // a register file holds at most 256
    private readonly Stack<Avm1Stack> _stacks = new();

    /// <summary>How deep the call chain under way is, and the instructions it has spent.</summary>
    public int Depth;
    public long Spent;

    /// <summary>A call's scopes that no closure kept.</summary>
    public readonly Stack<Avm1LexicalScope> Scopes = new();

    public RegisterLease RentRegisters(int count)
    {
        // Cleared when it came back, and a cleared value is undefined.
        var pool = _registers[count] ??= new();
        return new RegisterLease(pool, pool.TryPop(out var reused) ? reused : new Avm1Value[count]);
    }

    // Call arguments. A popped call's array is rented here; it comes back only when the callee said it copied what it
    // needed and kept nothing (MarkConsumed: host calls, Math's included, about 140 a song select tick). Any other callee
    // (a script function, an array literal, a builtin that may store it) keeps the array, as if it were new.
    private readonly Stack<Avm1Value[]>?[] _arguments = new Stack<Avm1Value[]>?[33]; // by count; longer lists are new
    private Avm1Value[]? _consumed;

    public Avm1Value[] RentArguments(int count) =>
        count < _arguments.Length && _arguments[count] is { } pool && pool.TryPop(out var reused) ? reused : new Avm1Value[count];

    /// <summary>The callee is done with these arguments and kept no reference to the list.</summary>
    public static void MarkConsumed(IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments is Avm1Value[] { Length: > 0 } array)
            Current._consumed = array;
    }

    /// <summary>After the call: the popped array back to the pool when its callee marked it consumed.</summary>
    public void ReleaseArguments(IReadOnlyList<Avm1Value> arguments)
    {
        if (_consumed is not { } array || !ReferenceEquals(array, arguments))
            return;
        _consumed = null;
        if (array.Length >= _arguments.Length)
            return;
        Array.Clear(array); // keep nothing alive from the finished call
        (_arguments[array.Length] ??= new()).Push(array);
    }

    public StackLease RentStack() => new(_stacks.TryPop(out var reused) ? reused : new Avm1Stack(this));

    public readonly struct RegisterLease(Stack<Avm1Value[]> pool, Avm1Value[] registers) : IDisposable
    {
        public Avm1Value[] Registers { get; } = registers;

        public void Dispose()
        {
            Array.Clear(Registers); // keep nothing alive from the finished call
            pool.Push(Registers);
        }
    }

    public readonly struct StackLease(Avm1Stack stack) : IDisposable
    {
        public Avm1Stack Stack { get; } = stack;

        public void Dispose()
        {
            Stack.Clear();
            Stack.Pool._stacks.Push(Stack);
        }
    }
}

/// <summary>
/// The operand stack: an array and a count. A pop only moves the count (no slot cleared: each clear of a value holding a
/// reference is a GC write barrier, tens of nanoseconds on the Switch); the lease clears the used part once at the end.
/// </summary>
internal sealed class Avm1Stack(Avm1ScratchPool pool)
{
    /// <summary>The pool of the thread it runs on.</summary>
    public readonly Avm1ScratchPool Pool = pool;

    private Avm1Value[] _items = new Avm1Value[32];
    private int _high; // the highest count reached since the last clear: what Clear has to wipe

    public int Count;

    public Avm1Value this[int index]
    {
        get => _items[index];
        set => _items[index] = value;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Add(Avm1Value value)
    {
        if (Count == _items.Length)
            Array.Resize(ref _items, _items.Length * 2);
        _items[Count++] = value;
        if (Count > _high)
            _high = Count;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Avm1Value Pop() => _items[--Count];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Avm1Value Peek() => _items[Count - 1];

    public void Clear()
    {
        Array.Clear(_items, 0, _high);
        Count = _high = 0;
    }
}
