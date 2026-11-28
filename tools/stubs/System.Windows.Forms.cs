// ============================================================================
//  COMPILE-TIME ONLY — System.Windows.Forms shim (never shipped to the game)
//  Assembly identity kept equal to .NET Framework's System.Windows.Forms
//  (4.0.0.0) so assemblies compiled against this shim bind to the real
//  framework assembly at runtime.
// ============================================================================
using System;
using System.Reflection;

[assembly: AssemblyVersion("4.0.0.0")]
[assembly: AssemblyFileVersion("4.0.0.0")]
[assembly: AssemblyTitle("COMPILE-TIME SHIM: System.Windows.Forms")]

namespace System.Windows.Forms
{
    // Windows virtual-key codes (same values as the real framework enum).
    public enum Keys
    {
        None = 0x00,
        Back = 0x08, Tab = 0x09, Return = 0x0D, Enter = 0x0D, ShiftKey = 0x10, ControlKey = 0x11, Menu = 0x12,
        Pause = 0x13, CapsLock = 0x14, Escape = 0x1B, Space = 0x20, PageUp = 0x21, PageDown = 0x22,
        End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
        PrintScreen = 0x2C, Insert = 0x2D, Delete = 0x2E,
        D0 = 0x30, D1 = 0x31, D2 = 0x32, D3 = 0x33, D4 = 0x34, D5 = 0x35, D6 = 0x36, D7 = 0x37, D8 = 0x38, D9 = 0x39,
        A = 0x41, B = 0x42, C = 0x43, D = 0x44, E = 0x45, F = 0x46, G = 0x47, H = 0x48, I = 0x49, J = 0x4A,
        K = 0x4B, L = 0x4C, M = 0x4D, N = 0x4E, O = 0x4F, P = 0x50, Q = 0x51, R = 0x52, S = 0x53, T = 0x54,
        U = 0x55, V = 0x56, W = 0x57, X = 0x58, Y = 0x59, Z = 0x5A,
        LWin = 0x5B, RWin = 0x5C,
        NumPad0 = 0x60, NumPad1 = 0x61, NumPad2 = 0x62, NumPad3 = 0x63, NumPad4 = 0x64,
        NumPad5 = 0x65, NumPad6 = 0x66, NumPad7 = 0x67, NumPad8 = 0x68, NumPad9 = 0x69,
        Multiply = 0x6A, Add = 0x6B, Subtract = 0x6D, Decimal = 0x6E, Divide = 0x6F,
        F1 = 0x70, F2 = 0x71, F3 = 0x72, F4 = 0x73, F5 = 0x74, F6 = 0x75,
        F7 = 0x76, F8 = 0x77, F9 = 0x78, F10 = 0x79, F11 = 0x7A, F12 = 0x7B,
        NumLock = 0x90, Scroll = 0x91,
        LShiftKey = 0xA0, RShiftKey = 0xA1, LControlKey = 0xA2, RControlKey = 0xA3, LMenu = 0xA4, RMenu = 0xA5,
    }

    [Flags]
    public enum KeysModifiers
    {
        None = 0,
        Alt = 0x10000,
        Control = 0x20000,
        Shift = 0x40000,
    }

    public class KeyEventArgs : EventArgs
    {
        public KeyEventArgs(Keys keyCode)
        {
            KeyCode = keyCode;
            Modifiers = KeysModifiers.None;
        }

        public Keys KeyCode { get; }
        public KeysModifiers Modifiers { get; }
        public Keys KeyData => KeyCode | (Keys)Modifiers;
        public bool Alt => (Modifiers & KeysModifiers.Alt) != 0;
        public bool Control => (Modifiers & KeysModifiers.Control) != 0;
        public bool Shift => (Modifiers & KeysModifiers.Shift) != 0;
        public bool Handled { get; set; }
        public bool SuppressKeyPress { get; set; }
    }

    public delegate void KeyEventHandler(object sender, KeyEventArgs e);
}
