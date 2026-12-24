using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics.Effects;
using WinRT;
using WinRT.Interop;

namespace Glass
{
    /// <summary>A Direct2D effect described for the compositor without Win2D: an effect id, its properties, its sources.</summary>
    sealed class D2DEffect(Guid id, object[] properties, params IGraphicsEffectSource[] sources) : IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectD2D1Interop
    {
        public string Name { get; set; } = "";
        public Guid Id => id;
        public object[] Properties => properties;
        public IGraphicsEffectSource[] Sources => sources;

        // Ids and property order: d2d1effects.h.
        public static D2DEffect Blur(IGraphicsEffectSource s, float sigma) => new(new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5"), [sigma, 1u /* balanced */, 1u /* hard border */], s);
        public static D2DEffect Saturation(IGraphicsEffectSource s, float amount) => new(new("5CB2D9CF-327D-459F-A0CE-40C0B2086BF7"), [amount], s);
        public static D2DEffect Transform(IGraphicsEffectSource s, float[] matrix3x2) => new(new("6AA97485-6354-4CFC-908C-E4A74F62C96C"), [1u /* linear */, 1u /* hard border */, matrix3x2, 1f], s);
    }

    [WindowsRuntimeType, WindowsRuntimeHelperType(typeof(ABI.Glass.IGraphicsEffectD2D1Interop)), Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
    interface IGraphicsEffectD2D1Interop
    {
        Guid Id { get; }
        object[] Properties { get; }
        IGraphicsEffectSource[] Sources { get; }
    }
}

namespace ABI.Glass
{
    [Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
    static unsafe class IGraphicsEffectD2D1Interop
    {
        public static readonly nint AbiToProjectionVftablePtr = Build();

        static nint Build()
        {
            var v = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(IGraphicsEffectD2D1Interop), sizeof(nint) * 9);
            *(IUnknownVftbl*)v = IUnknownVftbl.AbiToProjectionVftbl;
            v[3] = (nint)(delegate* unmanaged<nint, Guid*, int>)&GetEffectId;
            v[4] = (nint)(delegate* unmanaged<nint, nint, uint*, int*, int>)&GetNamedPropertyMapping;
            v[5] = (nint)(delegate* unmanaged<nint, uint*, int>)&GetPropertyCount;
            v[6] = (nint)(delegate* unmanaged<nint, uint, nint*, int>)&GetProperty;
            v[7] = (nint)(delegate* unmanaged<nint, uint, nint*, int>)&GetSource;
            v[8] = (nint)(delegate* unmanaged<nint, uint*, int>)&GetSourceCount;
            return (nint)v;
        }

        static global::Glass.IGraphicsEffectD2D1Interop Me(nint p) => ComWrappersSupport.FindObject<global::Glass.IGraphicsEffectD2D1Interop>(p);

        [UnmanagedCallersOnly] static int GetEffectId(nint p, Guid* id) { *id = Me(p).Id; return 0; }
        [UnmanagedCallersOnly] static int GetNamedPropertyMapping(nint p, nint name, uint* index, int* mapping) => unchecked((int)0x80004001);
        [UnmanagedCallersOnly] static int GetPropertyCount(nint p, uint* count) { *count = (uint)Me(p).Properties.Length; return 0; }
        [UnmanagedCallersOnly] static int GetSourceCount(nint p, uint* count) { *count = (uint)Me(p).Sources.Length; return 0; }

        [UnmanagedCallersOnly]
        static int GetProperty(nint p, uint i, nint* value)
        {
            try
            {
                object boxed = Me(p).Properties[i] switch
                {
                    float f => global::Windows.Foundation.PropertyValue.CreateSingle(f),
                    uint u => global::Windows.Foundation.PropertyValue.CreateUInt32(u),
                    float[] a => global::Windows.Foundation.PropertyValue.CreateSingleArray(a),
                    var other => throw new NotSupportedException(other.GetType().Name),
                };
                using var o = MarshalInspectable<object>.CreateMarshaler(boxed);
                return Marshal.QueryInterface(o.ThisPtr, new Guid("4BD682DD-7554-40E9-9A9B-82654EDE7E62") /* IPropertyValue */, out *value);
            }
            catch (Exception e) { Console.WriteLine("GetProperty: " + e.Message); return e.HResult; }
        }

        [UnmanagedCallersOnly]
        static int GetSource(nint p, uint i, nint* source)
        {
            try { *source = MarshalInterface<global::Windows.Graphics.Effects.IGraphicsEffectSource>.FromManaged(Me(p).Sources[i]); return 0; }
            catch (Exception e) { Console.WriteLine("GetSource: " + e.Message); return e.HResult; }
        }
    }
}
