using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// The provider as a movie sees it (free-movies.md): a global Wd with
//   Wd.get(name)           the value now, undefined while the name has none
//   Wd.has(name)           whether it has one
//   Wd.on(name, fn)        a state: fn(value) at once (undefined while it has none) and at every change;
//                          an event: fn(arguments...) each time it happens
//   a list (WdKind.List)   Wd.get(name, index), Wd.has(name, index); Wd.on(name, fn): fn(index, value) at once for
//                          every place that has a value, then whenever one changes (undefined: it is gone). A
//                          list's length is a state of its own (dan.exam.count), so a movie holds only what it shows.
//   ...(name, ..., player) the same for one drum's player by number, 1 the left drum, 2 the right
//   Wd.changes()           a count of the changes to the values published to this movie (music.* left out: they change
//                          every frame): the same number twice, nothing the engine tells it changed in between
//   Wd.setting(key)        the player's value of one of the skin's own settings (skin.json "settings"); undefined
//                          when the skin declares no such setting
//   Wd.word(key)           a text of the game's own word list, in the player's language; undefined without one
// Without a player a movie gets its own drum's: a part made once serves either drum and never learns its number. A
// movie that belongs to no drum (one both share, like the song's title) gets player 1's.
// The engine side is Publish (state) and Emit (event). Scopes are a check, not a wall: any name may be asked for at
// any time, and one without a value reads undefined.
public sealed partial class LumenPlayer
{
    // Drum 0 is "this movie's own"; a state's index is -1, a list's places their own (no key text made per read).
    // Name is the name's WdName.Id.
    private readonly Dictionary<ProvidedKey, LumenHostValue> _provided = [];
    private readonly Dictionary<(string Name, int Drum), List<(Avm1FunctionValue Function, Avm1Value This)>> _providerListeners = [];
    private HashSet<string>? _providerWarned;
    private readonly HashSet<string> _providerAsked = new(StringComparer.Ordinal);
    private bool _hasOwnDrum;

    // Hashed for every value told or read: a tuple's own hash mixes its three numbers one after the other.
    private readonly record struct ProvidedKey(int Name, int Index, int Drum)
    {
        public override int GetHashCode() => (Name << 2 | Drum) ^ Index << 14;
    }

    /// <summary>
    /// Takes the movie's <c>Wd.request(name, ...)</c>: null when the engine took it, else why not (the screen that set it
    /// decides; WdRequests). None set: no screen takes requests from this movie.
    /// </summary>
    public Func<string, LumenHostValue[], string?>? RequestHandler { get; set; }

    /// <summary>
    /// The skin's own settings as <c>Wd.setting(key)</c> reads them (the app sets it once; undefined: no such setting).
    /// </summary>
    public static Func<string, LumenHostValue>? SkinSetting { get; set; }

    /// <summary>The game's own word list as <c>Wd.word(key)</c> reads it (its frontend sets it once; null: no such word).</summary>
    public static Func<string, string?>? GameWord { get; set; }

    /// <summary>The movie's scripts name the provider (or it has asked it for something): it is one of ours, made for it.</summary>
    public bool UsesProvider { get; private set; }

    /// <summary>
    /// Whether anything in the movie can read what is published to it: its scripts name the provider, or it is a package,
    /// whose layers, clips and text fields may be bound to it. The game's own movies can't.
    /// </summary>
    public bool ReadsProvider => UsesProvider || Shows is not null || Ons is not null;

    /// <summary>
    /// Whether the movie can read one of the music's values (music.*: some change every tick, and the levels take a
    /// spectrum): a text of its scripts or fields names one, its package shows, tints or jumps by one, it has asked for
    /// one, or it is mirrored (<see cref="ProviderTap"/>).
    /// </summary>
    public bool ReadsMusic => ProviderTap is not null || (_readsMusic ??= namesMusic()) || _asksMusic;

    private bool? _readsMusic;
    private bool _asksMusic;

    private bool namesMusic() => named(static text => text.Contains(Music, StringComparison.Ordinal));

    // A text of the movie's scripts or fields, or a name its package shows, tints or jumps by.
    private bool named(Func<string, bool> matches) =>
        _movie.Strings.Any(text => matches(text.Value))
        || Shows?.Values.Any(show => matches(show.Name)) == true
        || Tints?.Values.Any(matches) == true
        || Ons?.Values.Any(rules => rules.Any(rule => matches(rule.Name))) == true;

    private readonly Dictionary<string, bool> _mayRead = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the movie can read this value, for one that takes work to find or to tell: a text of it holds the name or
    /// could begin it ("row.", "row.cro"), it has asked for it, or it is mirrored (<see cref="ProviderTap"/>).
    /// </summary>
    public bool MayRead(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ProviderTap is not null || _providerAsked.Contains(name) || couldName(name);
    }

    private bool couldName(string name)
    {
        if (_mayRead.TryGetValue(name, out var known))
            return known;
        var stem = name.IndexOf('.', StringComparison.Ordinal) + 1;
        return _mayRead[name] = named(text => begins(text, name, stem) || holds(text, name));

        // The text ends in the name's first letters, its "row." at least, and those are no name of their own.
        static bool begins(string text, string name, int stem)
        {
            var at = text.LastIndexOf(name[..stem], StringComparison.Ordinal);
            return at >= 0 && text.Length - at < name.Length && name.AsSpan().StartsWith(text.AsSpan(at))
                && WdNames.Find(text[at..]) is null;
        }

        static bool holds(string text, string name)
        {
            for (var at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
                if (at + name.Length == text.Length || !char.IsLetterOrDigit(text[at + name.Length])) // not row.crowns for row.crown
                    return true;
            return false;
        }
    }

    private const string Music = "music.";

    /// <summary>The provider's names this movie has read or listens to, so far.</summary>
    public IReadOnlyCollection<string> ProviderNames => _providerAsked;

    /// <summary>What this movie asked the provider for that is not one of its names (a mistyped name, most likely).</summary>
    public IReadOnlyCollection<string> ProviderUnknownNames => _providerWarned is { } warned ? warned : [];

    /// <summary>
    /// Told of everything the provider gives this movie, as it is given (a changed state, a list's place, an event): the
    /// skin editor's live link mirrors a running game's movies with it.
    /// </summary>
    public Action<LumenProvided>? ProviderTap
    {
        get;
        set
        {
            field = value;
            ReadersChanged++;
        }
    }

    /// <summary>Moves on whenever a movie can read something <see cref="MayRead"/> said it could not.</summary>
    public static int ReadersChanged { get; private set; }

    /// <summary>Every state and list place this movie holds now (for a link joining late).</summary>
    public IEnumerable<LumenProvided> ProvidedNow() => _provided.Select(static pair => pair.Key.Index >= 0
        ? new LumenProvided(WdKind.List, WdNames.All[pair.Key.Name].Name, pair.Key.Drum, pair.Key.Index, [pair.Value])
        : new LumenProvided(WdKind.State, WdNames.All[pair.Key.Name].Name, pair.Key.Drum, 0, [pair.Value]));

    /// <summary>A state's value as this movie would read it; undefined while it has none.</summary>
    public LumenHostValue Provided(string name, int drum = 0) => _provided.GetValueOrDefault(own(name, -1, drum));

    /// <summary>One place of a list as this movie would read it; undefined while it has none.</summary>
    public LumenHostValue ProvidedItem(string name, int index, int drum = 0) => _provided.GetValueOrDefault(own(name, index, drum));

    // A movie of no drum reads player 1's where it asks for "its own"; a name of the whole app has no drum.
    private ProvidedKey own(string name, int index, int drum) =>
        WdNames.Find(name) is { } known ? own(known, index, drum) : new(-1, index, drum);

    private ProvidedKey own(WdName known, int index, int drum) =>
        new(known.Id, index, drum == 0 && !_hasOwnDrum && known.Scope != "app" ? 1 : drum);

    private bool hasListeners(string name, int drum) =>
        _providerListeners.ContainsKey((name, drum))
        || drum == 1 && !_hasOwnDrum && _providerListeners.ContainsKey((name, 0));

    // Wd.changes(): a screen that redraws only when something changed asks it each frame (one call, not every value).
    private int _changes;

    private void countChange(string name)
    {
        if (!name.StartsWith(Music, StringComparison.Ordinal))
            _changes++;
    }

    /// <summary>
    /// Sets a state's value for this movie; its listeners hear of a change. Undefined withdraws it.
    /// <paramref name="drum"/>: 0 for the drum this movie belongs to, or the player's number (1 left, 2 right).
    /// </summary>
    public void Publish(string name, LumenHostValue value, int drum = 0)
    {
        if (WdNames.Find(name) is not { Kind: WdKind.State } entry)
            throw new ArgumentException($"'{name}' is not a state of the provider (WdNames).", nameof(name));
        // A name of the whole app (credits, the screen) says nothing about which drum the movie belongs to.
        if (drum == 0 && entry.Scope != "app") _hasOwnDrum = true;
        var key = new ProvidedKey(entry.Id, -1, drum);
        if (_provided.TryGetValue(key, out var before) ? before == value : value.Kind == LumenHostValueKind.Undefined)
            return;
        if (value.Kind == LumenHostValueKind.Undefined) _provided.Remove(key);
        else _provided[key] = value;
        if (entry.Scope != "play") _changesOutsidePlay++;
        countChange(name);
        ProviderTap?.Invoke(new(WdKind.State, name, drum, 0, [value]));
        if (hasListeners(name, drum))
            tell(name, drum, [fromHostValue(value)]);
        stateChanged(name);
    }

    /// <summary>
    /// This movie is one drum's: what it asks for without a player is that drum's, though it is told of nothing yet
    /// (<see cref="Publish(string, LumenHostValue, int)"/> without a drum says so too).
    /// </summary>
    public void BelongToDrum() => _hasOwnDrum = true;

    // Every change but the play's own values: some of those change each tick, and no set of states holds one.
    private int _changesOutsidePlay;
    private (ProvidedStates? States, int Version, int Changes) _held;

    /// <summary>
    /// Publishes every state of the set. A movie that holds all of it, and has been told nothing else since, is passed
    /// over: most ticks nothing changed.
    /// </summary>
    public void Publish(ProvidedStates states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var changes = _changesOutsidePlay;
        if (_held == (states, states.Version, changes))
            return;
        foreach (var (name, value, drum) in states.All)
            Publish(name, value, drum);
        // Held for certain once a whole pass changed nothing: a listener may have had one of them published anew.
        _held = _changesOutsidePlay == changes ? (states, states.Version, changes) : default;
    }

    /// <summary>Sets one place of a list (WdKind.List) for this movie; undefined withdraws it. Listeners get the index and the value.</summary>
    public void PublishItem(string name, int index, LumenHostValue value, int drum = 0)
    {
        if (WdNames.Find(name) is not { Kind: WdKind.List } entry)
            throw new ArgumentException($"'{name}' is not a list of the provider (WdNames).", nameof(name));
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        // A name of the whole app (credits, the screen) says nothing about which drum the movie belongs to.
        if (drum == 0 && entry.Scope != "app") _hasOwnDrum = true;
        var key = new ProvidedKey(entry.Id, index, drum);
        if (_provided.TryGetValue(key, out var before) ? before == value : value.Kind == LumenHostValueKind.Undefined)
            return;
        if (value.Kind == LumenHostValueKind.Undefined) _provided.Remove(key);
        else _provided[key] = value;
        if (entry.Scope != "play") _changesOutsidePlay++;
        countChange(name);
        ProviderTap?.Invoke(new(WdKind.List, name, drum, index, [value]));
        if (hasListeners(name, drum))
            tell(name, drum, [(double)index, fromHostValue(value)]);
    }

    /// <summary>Something happened at this moment on this movie's drum; listeners get the arguments in WdNames' order.</summary>
    public void Emit(string name, params ReadOnlySpan<LumenHostValue> arguments) => EmitFor(0, name, arguments);

    /// <summary>As <see cref="Emit"/>, for one player's drum by number (1 left, 2 right).</summary>
    public void EmitFor(int drum, string name, params ReadOnlySpan<LumenHostValue> arguments)
    {
        if (WdNames.Find(name) is not { Kind: WdKind.Event })
            throw new ArgumentException($"'{name}' is not an event of the provider (WdNames).", nameof(name));
        ProviderTap?.Invoke(new(WdKind.Event, name, drum, 0, arguments.ToArray()));
        heard(name, drum, arguments.Length > 0 ? arguments[0] : LumenHostValue.Undefined);
        if (_providerListeners.Count == 0)
            return;
        var converted = new Avm1Value[arguments.Length];
        for (var i = 0; i < arguments.Length; i++) converted[i] = fromHostValue(arguments[i]);
        tell(name, drum, converted);
    }

    private void tell(string name, int drum, Avm1Value[] arguments)
    {
        var told = false;
        void to(int listening)
        {
            if (!_providerListeners.TryGetValue((name, listening), out var listeners))
                return;
            if (LumenEdgeLog.Enabled)
                edge("in", $"Wd {name}{(listening == 0 ? "" : $" [player {listening}]")}({string.Join(", ", arguments.Select(static value => describe(toHostValue(value))))})");
            foreach (var (function, self) in listeners.ToArray()) // a listener may add another
                invokeFunction(_root, function, self, arguments, _activeContext);
            told = true;
        }
        to(drum);
        if (drum == 1 && !_hasOwnDrum) to(0); // a movie of no drum hears player 1 as "its own"
        if (told) drainActions();
    }

    // A colour as scripts give it: a theme name or "#rrggbb", 0xRRGGBB, or [r, g, b] (0..255).
    private uint? colourOf(Avm1Value value, string method)
    {
        if (value.String is { } name)
        {
            if (LumenTheme.Find(name) is { } found)
                return found;
            if ((_providerWarned ??= []).Add("colour " + name))
                Console.Error.WriteLine($"{Name ?? "A movie"}: Wd.{method}(\"{name}\"): the skin's theme.json has no such colour.");
            return null;
        }
        if (value.TryGetNumber(out var number) && double.IsFinite(number))
            return (uint)Math.Clamp(number, 0, 0xffffff);
        if (value.Object is Avm1ArrayObject { Values.Count: >= 3 } array)
        {
            uint channel(int i) => array.Values[i].TryGetNumber(out var c) && double.IsFinite(c) ? (uint)Math.Clamp(c, 0, 255) : 0;
            return channel(0) << 16 | channel(1) << 8 | channel(2);
        }
        return null;
    }

    private Avm1Object createProvider()
    {
        var wd = new Avm1Object();
        string? known(IReadOnlyList<Avm1Value> arguments, string method)
        {
            UsesProvider = true;
            if (arguments.Count > 0 && arguments[0].String is { } name && WdNames.Find(name) is not null)
            {
                if (_providerAsked.Add(name))
                {
                    if (!couldName(name))
                        ReadersChanged++;
                    if (name.StartsWith(Music, StringComparison.Ordinal))
                        _asksMusic = true;
                }
                return name;
            }
            // A mistyped name is the quiet failure of a pull API: say so, once, naming the movie.
            var asked = arguments.Count > 0 ? arguments[0].ToString() : "(nothing)";
            if ((_providerWarned ??= []).Add(asked))
                Console.Error.WriteLine($"{Name ?? "A movie"}: Wd.{method}(\"{asked}\") is not a name the engine provides (version {WdNames.Version}).");
            return null;
        }
        wd.Properties["version"] = (double)WdNames.Version;
        // The player argument, where given: 1 or 2. Anything else is the movie's own drum.
        static int drum(IReadOnlyList<Avm1Value> arguments, int at) =>
            arguments.Count > at && arguments[at].TryGetNumber(out var number) && number is 1 or 2 ? (int)number : 0;
        // A list's name takes its index before the player: the key asked for, and where the player argument is.
        ProvidedKey asked(string name, IReadOnlyList<Avm1Value> arguments)
        {
            var entry = WdNames.Find(name)!;
            if (entry.Kind != WdKind.List)
                return own(entry, -1, drum(arguments, 1));
            // A list read without a usable index finds nothing (-2 is no place).
            var index = arguments.Count > 1 && arguments[1].TryGetNumber(out var number) && number >= 0 ? (int)number : -2;
            return own(entry, index, drum(arguments, 2));
        }
        // get and has only read their arguments (into a key): the popped array can go back (Avm1ScratchPool).
        wd.Properties["get"] = new Avm1MethodWrapper((_, arguments) =>
        {
            var found = known(arguments, "get") is { } name && _provided.TryGetValue(asked(name, arguments), out var value)
                ? fromHostValue(value) : Avm1Value.Undefined;
            Avm1ScratchPool.MarkConsumed(arguments);
            return new Avm1Lookup(true, found);
        });
        wd.Properties["has"] = new Avm1MethodWrapper((_, arguments) =>
        {
            var found = known(arguments, "has") is { } name && _provided.ContainsKey(asked(name, arguments));
            Avm1ScratchPool.MarkConsumed(arguments);
            return new Avm1Lookup(true, found);
        });
        wd.Properties["on"] = new Avm1MethodWrapper((self, arguments) =>
        {
            if (known(arguments, "on") is { } name && arguments.Count > 1 && arguments[1].Object is Avm1FunctionValue function)
            {
                var player = drum(arguments, 2);
                if (!_providerListeners.TryGetValue((name, player), out var listeners))
                    _providerListeners[(name, player)] = listeners = [];
                listeners.Add((function, self));
                // A state's listener is told where things stand at once, value or none (undefined): a movie draws its
                // "nothing yet" look from the same function as everything else. An event has no "now".
                if (WdNames.Find(name)!.Kind == WdKind.State)
                    invokeFunction(_root, function, self,
                        [_provided.TryGetValue(own(name, -1, player), out var value) ? fromHostValue(value) : Avm1Value.Undefined], _activeContext);
                // A list's listener: every place that has a value, in order.
                if (WdNames.Find(name)!.Kind == WdKind.List)
                {
                    var (list, _, from) = own(name, 0, player);
                    foreach (var (index, value) in _provided.Where(pair => pair.Key.Drum == from && pair.Key.Index >= 0 && pair.Key.Name == list)
                        .Select(pair => (pair.Key.Index, pair.Value)).OrderBy(static each => each.Index).ToArray())
                        invokeFunction(_root, function, self, [(double)index, fromHostValue(value)], _activeContext);
                }
            }
            return new Avm1Lookup(true, Avm1Value.Undefined);
        });
        // Wd.setting("key"): the skin's own setting (no listener: they change only in the settings menu).
        wd.Properties["changes"] = new Avm1MethodWrapper((_, arguments) =>
        {
            Avm1ScratchPool.MarkConsumed(arguments);
            return new Avm1Lookup(true, (double)_changes);
        });
        wd.Properties["setting"] = new Avm1MethodWrapper((_, arguments) => new Avm1Lookup(true,
            arguments.Count > 0 && arguments[0].String is { } key && SkinSetting?.Invoke(key) is { } value ? fromHostValue(value) : Avm1Value.Undefined));
        wd.Properties["word"] = new Avm1MethodWrapper((_, arguments) => new Avm1Lookup(true,
            arguments.Count > 0 && arguments[0].String is { } key && GameWord?.Invoke(key) is { } word ? word : Avm1Value.Undefined));
        // Wd.format(value, "+{,}"): the value as a bound field's "format" shows it (LumenFormat).
        wd.Properties["format"] = new Avm1MethodWrapper((_, arguments) => new Avm1Lookup(true, arguments.Count < 1 ? ""
            : LumenFormat.Apply(arguments.Count > 1 ? arguments[1].String : null, toHostValue(arguments[0]), toAvmString(arguments[0]))));
        // Wd.color("course.oni"): the skin's colour (theme.json) as 0xRRGGBB; undefined (and said once) when it has none.
        wd.Properties["color"] = new Avm1MethodWrapper((_, arguments) => new Avm1Lookup(true,
            colourOf(arguments.Count > 0 ? arguments[0] : Avm1Value.Undefined, "color") is { } rgb ? (double)rgb : Avm1Value.Undefined));
        // Wd.tint(clip, colour[, alpha]): the clip drawn in that colour (a theme name, "#rrggbb", 0xRRGGBB or [r, g, b]),
        // its alpha multiplied by alpha (0..1, 1 when left out). False when the clip or the colour is not there.
        wd.Properties["tint"] = new Avm1MethodWrapper((_, arguments) =>
        {
            if (arguments.Count < 2 || arguments[0].Reference is not DisplayInstance clip
                || colourOf(arguments[1], "tint") is not { } rgb)
                return new Avm1Lookup(true, false);
            var alpha = arguments.Count > 2 && arguments[2].TryGetNumber(out var a) && double.IsFinite(a) ? (float)a : 1f;
            clip.ScriptColored = true;
            clip.Color = new ColorState(new((rgb >> 16 & 0xff) / 255f, (rgb >> 8 & 0xff) / 255f, (rgb & 0xff) / 255f, alpha), LumenRenderColor.Transparent);
            return new Avm1Lookup(true, true);
        });
        // Wd.request(name, ...): true when the engine took it. A refusal is no error in the movie; why is printed.
        wd.Properties["request"] = new Avm1MethodWrapper((_, arguments) =>
        {
            if (known(arguments, "request") is not { } name)
                return new Avm1Lookup(true, false);
            var values = arguments.Skip(1).Select(toHostValue).ToArray();
            var refused = WdNames.Find(name)!.Kind != WdKind.Request ? $"{name} is not a request (Wd.get or Wd.on reads it)"
                : name == "tween.cut" ? cutTween()
                : WdNames.Find(name)!.Scope == "app" ? WdRequests.App is { } app ? app.Take(name, values) : "the engine takes no app requests here"
                : RequestHandler is null ? "no screen takes requests from this movie"
                : RequestHandler(name, values);
            var call = $"Wd.request(\"{name}\"{string.Concat(values.Select(static value => ", " + describe(value)))})";
            if (LumenEdgeLog.Enabled)
                edge("out", $"{call} -> {refused ?? "taken"}");
            if (refused is not null)
                Console.Error.WriteLine($"{Name ?? "A movie"}: {call} refused: {refused}.");
            return new Avm1Lookup(true, refused is null);
        });
        return wd;
    }
}

/// <summary>Something the provider gave a movie: a state (one value), a list's place, or an event (its arguments).</summary>
public readonly record struct LumenProvided(WdKind Kind, string Name, int Drum, int Index, LumenHostValue[] Values);
