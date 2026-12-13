using System;
using System.Runtime.InteropServices;
using System.Text;

namespace IMHelper.Context
{
    internal static class Pdf
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Chunk
        {
            internal int Id, Break, Flags, Locale;
            internal Guid Format;
            internal int Kind;
            internal IntPtr Property;
            internal int Source, Start, Length;
        }

        [ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFilter
        {
            void Init(int flags, int count, IntPtr attributes, out int result);
            [PreserveSig] int GetChunk(out Chunk chunk);
            [PreserveSig] int GetText(ref int size, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] ushort[] data);
        }

        [ComImport, Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream
        {
            void Initialize(System.Runtime.InteropServices.ComTypes.IStream stream, int flags);
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateStreamOnFileEx(string path, int mode, int attributes, bool create,
            IntPtr template, out System.Runtime.InteropServices.ComTypes.IStream stream);

        internal static string Read(string path)
        {
            var type = Type.GetTypeFromCLSID(new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5"));
            var filter = (IFilter)Activator.CreateInstance(type);
            System.Runtime.InteropServices.ComTypes.IStream stream = null;
            try
            {
                SHCreateStreamOnFileEx(path, 32, 0, false, IntPtr.Zero, out stream);
                ((IInitializeWithStream)filter).Initialize(stream, 0);
                int flags;
                filter.Init(1 | 2 | 4 | 8 | 16, 0, IntPtr.Zero, out flags);
                var text = new StringBuilder();
                var buffer = new ushort[4096];
                for (int index = 0; index < 20000; index++)
                {
                    Chunk chunk;
                    int status = filter.GetChunk(out chunk);
                    if (status == unchecked((int)0x80041700)) return text.ToString();
                    Marshal.ThrowExceptionForHR(status);
                    if ((chunk.Flags & 1) == 0) continue;
                    if (chunk.Break >= 2) text.AppendLine();
                    else if (chunk.Break == 1) text.Append(' ');
                    while (text.Length <= 500000)
                    {
                        int size = buffer.Length;
                        int result = filter.GetText(ref size, buffer);
                        if (result == unchecked((int)0x80041701)) break;
                        Marshal.ThrowExceptionForHR(result);
                        for (int offset = 0; offset < size; offset++)
                            if (buffer[offset] != 0) text.Append((char)buffer[offset]);
                        if (result != 0 || size <= 0) break;
                    }
                    if (text.Length > 500000) break;
                }
                throw new ContextError("PDF 过大，请分章节导入。");
            }
            finally
            {
                Marshal.ReleaseComObject(filter);
                if (stream != null) Marshal.ReleaseComObject(stream);
            }
        }
    }
}
