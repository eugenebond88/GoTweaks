using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace XboxGamingBarHelper.RTSS.Styles
{
    /// <summary>A frame time graph inside an overlay. RTSS fills in the data.</summary>
    internal struct OverlayGraph
    {
        public int Width;
        public int Height;
        public float MaxMs;
        public bool IsFilled;
    }

    /// <summary>
    /// Shows text in the overlay of RTSS.
    /// Every program with an overlay has a slot in the memory it shares with RTSS, and the last
    /// slot in use decides the font and the zoom of all of them. The Overlay Editor of RTSS sends
    /// its font even while its overlay shows nothing, which made ours twice as big when its slot
    /// came later. RTSSSharedMemoryNET always takes the first free slot; this takes the last.
    /// </summary>
    internal static unsafe class OverlaySlot
    {
        // RTSS_SHARED_MEMORY in RTSSSharedMemory.h of the RTSS SDK
        private const int VersionOffset = 4;
        private const int EntrySizeOffset = 20;
        private const int EntryArrayOffset = 24;
        private const int EntryCountOffset = 28;
        private const int FrameOffset = 32;
        private const int BusyOffset = 36;

        // RTSS_SHARED_MEMORY_OSD_ENTRY
        private const int OwnerOffset = 256;
        private const int OwnerLength = 256;
        private const int ObjectsOffset = 256 + 256 + 4096;
        private const int LongTextOffset = ObjectsOffset + 262144;
        private const int LongTextLength = 32768;
        private const uint LongTextVersion = 0x00020014;

        // RTSS_EMBEDDED_OBJECT_GRAPH
        private const int GraphSize = 36;
        private const int GraphSignature = 0x47523030; // 'GR00'
        private const int GraphIsFilled = 1;
        private const int GraphShowsFrameTime = 4;

        /// <summary>Position of a graph for the OBJ tag.</summary>
        public static int GraphOffset(int index) => index * GraphSize;

        public static void Show(string owner, string text, OverlayGraph[] graphs)
        {
            byte[] bytes = Encoding.Default.GetBytes(text + "\0");
            if (bytes.Length > LongTextLength) throw new ArgumentException($"The overlay text is too long ({bytes.Length} bytes)");

            WithMemory(memory =>
            {
                if (*(uint*)(memory + VersionOffset) < LongTextVersion) throw new NotSupportedException("RTSS is too old");

                byte* entry = TakeLast(memory, owner);
                for (int i = 0; i < graphs.Length; i++) Write(entry + ObjectsOffset + GraphOffset(i), graphs[i]);
                Write(entry + LongTextOffset, bytes);
            });
        }

        public static void Release(string owner)
        {
            WithMemory(memory =>
            {
                for (uint i = 1; i < Count(memory); i++)
                {
                    if (ReadOwner(Entry(memory, i)) == owner) Clear(memory, i);
                }
            });
        }

        /// <summary>The last slot that is free or already ours. Slot 0 belongs to MSI Afterburner.</summary>
        private static byte* TakeLast(byte* memory, string owner)
        {
            byte* taken = null;
            for (uint i = Count(memory) - 1; i > 0; i--)
            {
                byte* entry = Entry(memory, i);
                string current = ReadOwner(entry);
                if (taken != null)
                {
                    // Left over from a crash, or from when a later slot wasn't free yet.
                    if (current == owner) Clear(memory, i);
                }
                else if (current == owner)
                {
                    taken = entry;
                }
                else if (current.Length == 0)
                {
                    Clear(memory, i);
                    Write(entry + OwnerOffset, Encoding.Default.GetBytes(owner + "\0"));
                    taken = entry;
                }
            }
            if (taken == null) throw new InvalidOperationException("Other programs use all overlay slots of RTSS");
            return taken;
        }

        /// <summary>Runs the action while RTSS doesn't draw. Throws if RTSS isn't running.</summary>
        private static void WithMemory(MemoryAction action)
        {
            using (var file = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.ReadWrite))
            using (var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite))
            {
                byte* memory = null;
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref memory);
                try
                {
                    ref int busy = ref *(int*)(memory + BusyOffset);

                    // Drawing takes a moment. Locked for longer means that a program crashed.
                    int start = Environment.TickCount;
                    while (Interlocked.CompareExchange(ref busy, 1, 0) != 0 && Environment.TickCount - start < 100) Thread.Sleep(0);
                    try
                    {
                        action(memory);
                        Interlocked.Increment(ref *(int*)(memory + FrameOffset)); // tells RTSS to read again
                    }
                    finally
                    {
                        Volatile.Write(ref busy, 0);
                    }
                }
                finally
                {
                    view.SafeMemoryMappedViewHandle.ReleasePointer();
                }
            }
        }

        private delegate void MemoryAction(byte* memory);

        private static uint Count(byte* memory) => *(uint*)(memory + EntryCountOffset);

        private static byte* Entry(byte* memory, uint index) =>
            memory + *(uint*)(memory + EntryArrayOffset) + (long)index * *(uint*)(memory + EntrySizeOffset);

        private static string ReadOwner(byte* entry)
        {
            int length = 0;
            while (length < OwnerLength && entry[OwnerOffset + length] != 0) length++;
            return Encoding.Default.GetString(entry + OwnerOffset, length);
        }

        private static void Clear(byte* memory, uint index)
        {
            byte* entry = Entry(memory, index);
            Write(entry, new byte[*(uint*)(memory + EntrySizeOffset)]);
        }

        private static void Write(byte* target, byte[] bytes)
        {
            Marshal.Copy(bytes, 0, (IntPtr)target, bytes.Length);
        }

        private static void Write(byte* target, OverlayGraph graph)
        {
            int* header = (int*)target;
            header[0] = GraphSignature;
            header[1] = GraphSize;
            header[2] = graph.Width;
            header[3] = graph.Height;
            header[4] = 0; // margin
            header[5] = GraphShowsFrameTime | (graph.IsFilled ? GraphIsFilled : 0);
            ((float*)target)[6] = 0;
            ((float*)target)[7] = graph.MaxMs * 1000;
            header[8] = 0; // no data of our own
        }
    }
}
