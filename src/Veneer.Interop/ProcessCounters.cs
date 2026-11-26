using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Veneer.Interop;

/// <summary>Counters .NET does not give through <see cref="Process"/>: the GDI and USER objects a process holds (for tools/perf).</summary>
public static class ProcessCounters
{
    /// <summary>GDI and USER object counts now. Both are 0 when the process has exited or cannot be read.</summary>
    public static (int Gdi, int User) GuiObjects(Process process)
    {
        try
        {
            var handle = (HANDLE)process.Handle;
            return ((int)PInvoke.GetGuiResources(handle, GET_GUI_RESOURCES_FLAGS.GR_GDIOBJECTS),
                    (int)PInvoke.GetGuiResources(handle, GET_GUI_RESOURCES_FLAGS.GR_USEROBJECTS));
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (0, 0);
        }
    }
}
