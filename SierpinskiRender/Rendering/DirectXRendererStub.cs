using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SierpinskiRender.Rendering
{
    // Placeholder for a future DirectX-backed renderer. It exposes the same API as PersistentVector3DCanvas
    // so it can be swapped in easily. For now, this only detects if d3d11.dll is available on the host machine.
    public class DirectXRendererStub : PersistentVector3DCanvas
    {
        public bool DirectXAvailable { get; }

        public DirectXRendererStub()
        {
            try
            {
                var handle = LoadLibrary("d3d11.dll");
                if (handle != IntPtr.Zero)
                {
                    DirectXAvailable = true;
                    FreeLibrary(handle);
                }
            }
            catch
            {
                DirectXAvailable = false;
            }
        }

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);
    }
}
