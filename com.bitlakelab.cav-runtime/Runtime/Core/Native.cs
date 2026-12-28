using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>Marks a static method native code calls back. IL2CPP looks the attribute up by
    /// name, so this one serves without a reference to UnityEngine.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MonoPInvokeCallbackAttribute : Attribute
    {
        public MonoPInvokeCallbackAttribute(Type type) { }
    }

    /// <summary>The runtime's C functions (cavs_mesh.h). Strings go in as NUL-terminated UTF-8;
    /// every char * that comes back is freed with <c>cavs_mesh_free_string</c>.</summary>
    internal static class Native
    {
#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
        private const string Library = "__Internal";
#else
        private const string Library = "mesh_ffi";
#endif
        private const CallingConvention C = CallingConvention.Cdecl;

        [UnmanagedFunctionPointer(C)]
        internal delegate int Callback(IntPtr text, IntPtr user);

        internal delegate IntPtr PlainCall(IntPtr mesh, out IntPtr err);
        internal delegate IntPtr TextCall(IntPtr mesh, byte[] text, out IntPtr err);
        internal delegate IntPtr ModelCall(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);

        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_open(byte[] config, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern void cavs_mesh_close(IntPtr mesh);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_version();
        [DllImport(Library, CallingConvention = C)]
        internal static extern void cavs_mesh_free_string(IntPtr s);

        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_ensure_progress(IntPtr mesh, byte[] model, byte[] options, Callback onEvent, IntPtr user, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_chat_stream(IntPtr mesh, byte[] model, byte[] request, Callback onText, IntPtr user, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_chat_or_escalate(IntPtr mesh, byte[] local, byte[] remote, byte[] request, float threshold, out IntPtr err);

        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_catalog(IntPtr mesh, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_sources_catalog(IntPtr mesh, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_installed(IntPtr mesh, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_device_info(IntPtr mesh, out IntPtr err);

        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_license(IntPtr mesh, byte[] id, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_read_file(IntPtr mesh, byte[] key, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_remove(IntPtr mesh, byte[] model, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_unload(IntPtr mesh, byte[] model, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_session_reset(IntPtr mesh, byte[] session, out IntPtr err);

        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_embed(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_transcribe(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_speak(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_segment(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_infer(IntPtr mesh, byte[] model, byte[] inputs, out IntPtr err);
        /// <summary>Since runtime 0.10.0; an older library throws EntryPointNotFoundException.</summary>
        [DllImport(Library, CallingConvention = C)]
        internal static extern IntPtr cavs_mesh_decide(IntPtr mesh, byte[] model, byte[] request, out IntPtr err);

        /// <summary><paramref name="s"/> as NUL-terminated UTF-8.</summary>
        internal static byte[] Utf8(string s)
        {
            s = s ?? "";
            var bytes = new byte[Encoding.UTF8.GetByteCount(s) + 1];
            Encoding.UTF8.GetBytes(s, 0, s.Length, bytes, 0);
            return bytes;
        }

        /// <summary>Copies the UTF-8 string at <paramref name="p"/>.</summary>
        internal static byte[] Bytes(IntPtr p)
        {
            if (p == IntPtr.Zero) return Array.Empty<byte>();
            var n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            var bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return bytes;
        }

        /// <summary>Copies a string the runtime returned, and frees it.</summary>
        internal static string Take(IntPtr p)
        {
            if (p == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(p); }
            finally { cavs_mesh_free_string(p); }
        }
    }
}
