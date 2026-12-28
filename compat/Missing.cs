// Things the Quest build stripped that RETUBED-Coop names.
using System;
using Il2CppInterop.Runtime.Injection;

namespace PortTest { internal static class Placeholder { } } // RETUBED's test kit: only a using of it remains

namespace UnityEngine
{
    /// Unity's low-pass filter isn't in the Quest build (the game uses FMOD). Muffling a voice behind walls does
    /// nothing here; the voice itself plays.
    public sealed class AudioLowPassFilter : MonoBehaviour
    {
        public AudioLowPassFilter(IntPtr ptr) : base(ptr) { }
        public AudioLowPassFilter() : base(ClassInjector.DerivedConstructorPointer<AudioLowPassFilter>()) => ClassInjector.DerivedConstructorBody(this);
        public float cutoffFrequency = 22000f;
        public float lowpassResonanceQ = 1f;
    }
}
