using System;
using System.Runtime.InteropServices;

namespace MineServer
{
    /// <summary>SetThreadExecutionState: tiene sveglio il PC (niente sospensione automatica) finché serve.</summary>
    public static class NativeAwake
    {
        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;
        static bool? current;

        /// <summary>Va chiamato sempre dallo stesso thread (quello della finestra).</summary>
        public static void Set(bool on)
        {
            if (current == on) return;
            try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS); current = on; }
            catch { }
        }

        public static void Release() { Set(false); }
    }
}
