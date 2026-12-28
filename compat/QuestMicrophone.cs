// Unity's Microphone class isn't in the Quest build. This one has the members RETUBED-Coop uses, on Condiment's
// native microphone (host/voice.inc: AAudio, the headset mic with echo cancelling, 16 kHz mono int16), which is
// already the rate RETUBED-Coop records at. Start gives a looping clip that GetPosition fills from the native mic.
using System;
using System.Runtime.InteropServices;

namespace UnityEngine
{
    public static class Microphone
    {
        public const string Device = "Quest microphone";
        public static string[] devices => Native.Ok ? new[] { Device } : Array.Empty<string>();
        static MicClip open;

        public static MicClip Start(string deviceName, bool loop, int lengthSec, int frequency)
        {
            if (!Native.Ok) return null;
            if (frequency != MicClip.Rate) throw new InvalidOperationException($"the Quest microphone records at {MicClip.Rate} Hz");
            int r = Native.Mic(1);
            if (r != 0) { CoopCompat.Log?.LogWarning($"microphone didn't open ({r}): is the game allowed to use it? (Settings > Privacy)"); return null; }
            open = new MicClip(Math.Max(1, lengthSec) * frequency);
            return open;
        }
        public static int GetPosition(string deviceName) => open == null ? -1 : open.Pump();
        public static bool IsRecording(string deviceName) => open != null;
        public static void End(string deviceName)
        {
            open = null;
            if (Native.Ok) Native.Mic(0);
        }

        /// Condiment's native audio, found through the host library (H3MOD_HOST_LIB).
        internal static class Native
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int FMic(int on);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int FRead(short[] buf, int max);
            internal static readonly FMic Mic;
            internal static readonly FRead Read;
            internal static readonly bool Ok;
            static Native()
            {
                try
                {
                    var lib = NativeLibrary.Load(Environment.GetEnvironmentVariable("H3MOD_HOST_LIB"));
                    if (NativeLibrary.TryGetExport(lib, "h3voice_mic", out var m) && NativeLibrary.TryGetExport(lib, "h3voice_read", out var rd))
                    {
                        Mic = Marshal.GetDelegateForFunctionPointer<FMic>(m);
                        Read = Marshal.GetDelegateForFunctionPointer<FRead>(rd);
                        Ok = true;
                    }
                }
                catch (Exception e) { CoopCompat.Log?.LogWarning("no Condiment voice: " + e.Message); }
            }
        }
    }

    /// The looping recording buffer Unity's Microphone.Start returns, with what RETUBED-Coop reads of it.
    public sealed class MicClip
    {
        public const int Rate = 16000;
        readonly float[] ring;
        readonly short[] chunk = new short[4096];
        int write;
        internal MicClip(int samples) => ring = new float[samples];
        public int samples => ring.Length;
        public int channels => 1;
        public int frequency => Rate;

        /// Moves what the native mic recorded since last time into the ring; returns the write position.
        internal int Pump()
        {
            for (int n; (n = Microphone.Native.Read(chunk, chunk.Length)) > 0;)
                for (int i = 0; i < n; i++) { ring[write] = chunk[i] / 32768f; write = (write + 1) % ring.Length; }
            return write;
        }

        public bool GetData(float[] data, int offsetSamples)
        {
            for (int i = 0; i < data.Length; i++) data[i] = ring[(offsetSamples + i) % ring.Length];
            return true;
        }

        public static implicit operator bool(MicClip c) => c != null;
    }
}
