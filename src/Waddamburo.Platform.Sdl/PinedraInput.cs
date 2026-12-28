using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_Scancode;

namespace Waddamburo.Platform.Sdl;

/// <summary>
/// The MiSTer's keyboard and pads as the Pinedra core passes them on: the input ring in its control block at
/// 0x3100_0000, block version 3 and later, read through /dev/mem as Pinedra's SDL2 build reads it (Pinedra SDK,
/// SDL_pinedrainput.c). MiSTer's main program holds every input device, so SDL sees none of them. A thread reads the
/// ring every millisecond and stamps what it finds on SDL's clock, as SDL stamps its own events; the game loop takes
/// them with <see cref="TryTake"/>. Pads come as pad1 to pad4 (MiSTer's numbers, by first use); their sticks are left
/// out, but MiSTer's main program presses the d-pad for a left stick pushed past its threshold.
/// </summary>
internal sealed unsafe class PinedraInput : IDisposable
{
    private const uint ControlBlock = 0x31000000, ControlSize = 0x3000;
    private const uint Signature = 0x52444E50; // "PNDR"
    private const int Count = 0x2000, Entries = 0x2800, RingSize = 256;

    // A pad's button word, bit by bit: the d-pad (right, left, down, up), then A B X Y L R Select Start L2 R2 L3 R3,
    // named for the place SDL's gamepad mapping gives them (A bottom) as Pinedra's SDL2 build does.
    private static readonly (SdlInputKind Kind, int Code)[] PadBits =
    [
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START),
        (SdlInputKind.PadTrigger, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER),
        (SdlInputKind.PadTrigger, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK),
        (SdlInputKind.PadButton, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK),
    ];

    private readonly byte* _block;
    private readonly ConcurrentQueue<Event> _events = new();
    private readonly uint[] _buttons = new uint[SdlApplication.MaximumPads];
    private readonly bool[] _seen = new bool[SdlApplication.MaximumPads];
    private readonly Thread _thread;
    private volatile bool _stopping;
    private uint _next;

    /// <summary>An input pressed or released, at <paramref name="TimestampNs"/> on SDL's clock.</summary>
    public readonly record struct Event(SdlInput Input, bool Pressed, ulong TimestampNs);

    private PinedraInput(byte* block)
    {
        _block = block;
        // Only what happens from now on.
        _next = word(Count);
        _thread = new Thread(run) { IsBackground = true, Name = "Pinedra input", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>The ring, or null without a Pinedra core of block version 3 or later (or off the MiSTer).</summary>
    public static PinedraInput? TryOpen()
    {
        if (!OperatingSystem.IsLinux())
            return null;
        var fd = Libc.Open("/dev/mem", Libc.ReadOnly | Libc.Sync | Libc.CloseOnExec);
        if (fd < 0)
            return null;
        var block = Libc.Map(0, (nint)ControlSize, Libc.ProtRead, Libc.MapShared, fd, unchecked((nint)ControlBlock));
        _ = Libc.Close(fd);
        if (block == -1)
            return null;
        var words = (uint*)block;
        var version = Volatile.Read(ref words[0x10 / 4]) == Signature ? Volatile.Read(ref words[0x14 / 4]) : 0;
        if (version >= 3)
            return new PinedraInput((byte*)block);
        _ = Libc.Unmap(block, (nint)ControlSize);
        return null;
    }

    /// <summary>The next input read, oldest first.</summary>
    public bool TryTake(out Event input) => _events.TryDequeue(out input);

    private uint word(int offset) => Volatile.Read(ref Unsafe.AsRef<uint>(_block + offset));

    private void run()
    {
        while (!_stopping)
        {
            poll();
            // Not Thread.Sleep(1), which goes through the runtime: with it this thread took 8 % of a core in a song, now 5 %.
            _ = Libc.Sleep(1000);
        }
    }

    // The event to read next. Right after a core load the count is still what the last core left there, which can be any
    // number, until the first event starts it over: a smaller count is always a core loaded since.
    internal static uint Next(uint next, uint count)
    {
        if (count < next)
            next = 0;
        return count - next > RingSize ? count - RingSize : next; // the oldest the ring still holds
    }

    private void poll()
    {
        var count = word(Count);
        _next = Next(_next, count);
        if (_next == count)
            return;
        var now = SDL_GetTicksNS();
        while (_next != count)
        {
            var entry = Entries + 8 * (int)(_next % RingSize);
            uint payload = word(entry), header = word(entry + 4);
            if (header >> 16 != (_next & 0xFFFF))
                break; // not in memory yet
            var type = (int)(header >> 12) & 15;
            if (type == 1)
                key(payload, now);
            // 3 + 2n: pad n's buttons (pad 0 since block version 3, pads 1 to 5 since core 1.6.0); 2, mice, and 4 + 2n,
            // sticks, are not read.
            else if (type is >= 3 and <= 13 && (type & 1) == 1)
                pad((type - 3) / 2, payload, now);
            _next++;
        }
    }

    // hps_io's ps2_key: [9] pressed, [8] an E0 prefix, [7:0] the PS/2 set 2 code.
    private void key(uint payload, ulong now)
    {
        var code = (int)(payload & 0xFF);
        var scancode = (payload & 0x100) != 0 ? extended(code) : basic(code);
        if (scancode == SDL_SCANCODE_UNKNOWN)
            return;
        var input = new SdlInput(SdlInputKind.Key, (int)scancode);
        if (scancode == SDL_SCANCODE_PAUSE)
        {
            // The core reports Pause only pressed.
            _events.Enqueue(new Event(input, true, now));
            _events.Enqueue(new Event(input, false, now));
            return;
        }
        _events.Enqueue(new Event(input, (payload & 0x200) != 0, now));
    }

    private void pad(int index, uint buttons, ulong now)
    {
        if (index >= _buttons.Length)
            return;
        if (!_seen[index])
        {
            _seen[index] = true;
            Console.WriteLine($"Controller pad{index + 1}: MiSTer gamepad {index + 1} (Pinedra)");
        }
        var changed = (buttons ^ _buttons[index]) & 0xFFFF;
        _buttons[index] = buttons;
        for (var bit = 0; changed != 0; bit++, changed >>= 1)
            if ((changed & 1) != 0)
                _events.Enqueue(new Event(new SdlInput(PadBits[bit].Kind, PadBits[bit].Code, index + 1), ((buttons >> bit) & 1) != 0, now));
    }

    private static SDL_Scancode basic(int code) => code switch
    {
        0x01 => SDL_SCANCODE_F9, 0x03 => SDL_SCANCODE_F5, 0x04 => SDL_SCANCODE_F3, 0x05 => SDL_SCANCODE_F1,
        0x06 => SDL_SCANCODE_F2, 0x07 => SDL_SCANCODE_F12, 0x09 => SDL_SCANCODE_F10, 0x0A => SDL_SCANCODE_F8,
        0x0B => SDL_SCANCODE_F6, 0x0C => SDL_SCANCODE_F4, 0x0D => SDL_SCANCODE_TAB, 0x0E => SDL_SCANCODE_GRAVE,
        0x11 => SDL_SCANCODE_LALT, 0x12 => SDL_SCANCODE_LSHIFT, 0x14 => SDL_SCANCODE_LCTRL, 0x15 => SDL_SCANCODE_Q,
        0x16 => SDL_SCANCODE_1, 0x1A => SDL_SCANCODE_Z, 0x1B => SDL_SCANCODE_S, 0x1C => SDL_SCANCODE_A,
        0x1D => SDL_SCANCODE_W, 0x1E => SDL_SCANCODE_2, 0x21 => SDL_SCANCODE_C, 0x22 => SDL_SCANCODE_X,
        0x23 => SDL_SCANCODE_D, 0x24 => SDL_SCANCODE_E, 0x25 => SDL_SCANCODE_4, 0x26 => SDL_SCANCODE_3,
        0x29 => SDL_SCANCODE_SPACE, 0x2A => SDL_SCANCODE_V, 0x2B => SDL_SCANCODE_F, 0x2C => SDL_SCANCODE_T,
        0x2D => SDL_SCANCODE_R, 0x2E => SDL_SCANCODE_5, 0x31 => SDL_SCANCODE_N, 0x32 => SDL_SCANCODE_B,
        0x33 => SDL_SCANCODE_H, 0x34 => SDL_SCANCODE_G, 0x35 => SDL_SCANCODE_Y, 0x36 => SDL_SCANCODE_6,
        0x3A => SDL_SCANCODE_M, 0x3B => SDL_SCANCODE_J, 0x3C => SDL_SCANCODE_U, 0x3D => SDL_SCANCODE_7,
        0x3E => SDL_SCANCODE_8, 0x41 => SDL_SCANCODE_COMMA, 0x42 => SDL_SCANCODE_K, 0x43 => SDL_SCANCODE_I,
        0x44 => SDL_SCANCODE_O, 0x45 => SDL_SCANCODE_0, 0x46 => SDL_SCANCODE_9, 0x49 => SDL_SCANCODE_PERIOD,
        0x4A => SDL_SCANCODE_SLASH, 0x4B => SDL_SCANCODE_L, 0x4C => SDL_SCANCODE_SEMICOLON, 0x4D => SDL_SCANCODE_P,
        0x4E => SDL_SCANCODE_MINUS, 0x51 => SDL_SCANCODE_INTERNATIONAL1, 0x52 => SDL_SCANCODE_APOSTROPHE,
        0x54 => SDL_SCANCODE_LEFTBRACKET, 0x55 => SDL_SCANCODE_EQUALS, 0x58 => SDL_SCANCODE_CAPSLOCK,
        0x59 => SDL_SCANCODE_RSHIFT, 0x5A => SDL_SCANCODE_RETURN, 0x5B => SDL_SCANCODE_RIGHTBRACKET,
        0x5D => SDL_SCANCODE_BACKSLASH, 0x61 => SDL_SCANCODE_NONUSBACKSLASH, 0x66 => SDL_SCANCODE_BACKSPACE,
        0x69 => SDL_SCANCODE_KP_1, 0x6A => SDL_SCANCODE_INTERNATIONAL3, 0x6B => SDL_SCANCODE_KP_4,
        0x6C => SDL_SCANCODE_KP_7, 0x70 => SDL_SCANCODE_KP_0, 0x71 => SDL_SCANCODE_KP_PERIOD, 0x72 => SDL_SCANCODE_KP_2,
        0x73 => SDL_SCANCODE_KP_5, 0x74 => SDL_SCANCODE_KP_6, 0x75 => SDL_SCANCODE_KP_8, 0x76 => SDL_SCANCODE_ESCAPE,
        0x77 => SDL_SCANCODE_NUMLOCKCLEAR, 0x78 => SDL_SCANCODE_F11, 0x79 => SDL_SCANCODE_KP_PLUS,
        0x7A => SDL_SCANCODE_KP_3, 0x7B => SDL_SCANCODE_KP_MINUS, 0x7C => SDL_SCANCODE_KP_MULTIPLY,
        0x7D => SDL_SCANCODE_KP_9, 0x7E => SDL_SCANCODE_SCROLLLOCK, 0x83 => SDL_SCANCODE_F7,
        0x84 => SDL_SCANCODE_SYSREQ,
        _ => SDL_SCANCODE_UNKNOWN,
    };

    // After an E0 prefix (the media keys left out).
    private static SDL_Scancode extended(int code) => code switch
    {
        0x11 => SDL_SCANCODE_RALT, 0x14 => SDL_SCANCODE_RCTRL, 0x1F => SDL_SCANCODE_LGUI, 0x27 => SDL_SCANCODE_RGUI,
        0x2F => SDL_SCANCODE_APPLICATION, 0x4A => SDL_SCANCODE_KP_DIVIDE, 0x5A => SDL_SCANCODE_KP_ENTER,
        0x69 => SDL_SCANCODE_END, 0x6B => SDL_SCANCODE_LEFT, 0x6C => SDL_SCANCODE_HOME, 0x70 => SDL_SCANCODE_INSERT,
        0x71 => SDL_SCANCODE_DELETE, 0x72 => SDL_SCANCODE_DOWN, 0x74 => SDL_SCANCODE_RIGHT, 0x75 => SDL_SCANCODE_UP,
        0x77 => SDL_SCANCODE_PAUSE, 0x7A => SDL_SCANCODE_PAGEDOWN, 0x7C => SDL_SCANCODE_PRINTSCREEN,
        0x7D => SDL_SCANCODE_PAGEUP,
        _ => SDL_SCANCODE_UNKNOWN,
    };

    public void Dispose()
    {
        if (_stopping)
            return;
        _stopping = true;
        _thread.Join();
        _ = Libc.Unmap((nint)_block, (nint)ControlSize);
    }
}
