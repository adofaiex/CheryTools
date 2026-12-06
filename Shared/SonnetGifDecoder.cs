using System;
using System.Collections.Generic;
using System.IO;

namespace CheryTools.Sonnet.Shared
{
    // Decoded GIF: full-size RGBA32 frames plus their display delay in seconds.
    internal sealed class SonnetGifImage
    {
        internal int Width;
        internal int Height;
        internal readonly List<byte[]> Frames = new List<byte[]>();
        internal readonly List<float> Delays = new List<float>();
    }

    // Minimal GIF87a/89a decoder (no external dependencies, no Unity calls). It composites every frame
    // onto a canvas honouring the graphic control extension: transparency index, disposal method 2
    // (restore background) and 3 (restore previous), interlaced frames and local colour tables.
    internal static class SonnetGifDecoder
    {
        private const int MaxFrames = 512;
        private const long MaxPixels = 4096L * 4096L;

        internal static bool IsGif(byte[] data)
        {
            return data != null && data.Length > 13
                && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F'
                && data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a';
        }

        internal static SonnetGifImage Decode(byte[] data)
        {
            if (!IsGif(data)) return null;
            try { return DecodeInternal(data); }
            catch { return null; }
        }

        private static SonnetGifImage DecodeInternal(byte[] data)
        {
            int pos = 6;
            int width = ReadU16(data, pos); pos += 2;
            int height = ReadU16(data, pos); pos += 2;
            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return null;
            int packed = data[pos++];
            pos += 2; // background colour index + pixel aspect ratio
            byte[] globalTable = null;
            if ((packed & 0x80) != 0)
            {
                int size = 3 * (1 << ((packed & 0x07) + 1));
                if (pos + size > data.Length) return null;
                globalTable = new byte[size];
                Buffer.BlockCopy(data, pos, globalTable, 0, size);
                pos += size;
            }

            var image = new SonnetGifImage { Width = width, Height = height };
            var canvas = new byte[width * height * 4];
            byte[] restoreSnapshot = null;
            int pendingDisposal = 0;
            int pendingLeft = 0, pendingTop = 0, pendingWidth = 0, pendingHeight = 0;
            int transparentIndex = -1;
            int delayHundredths = 0;
            int disposal = 0;

            while (pos < data.Length && image.Frames.Count < MaxFrames)
            {
                int block = data[pos++];
                if (block == 0x3B) break;
                if (block == 0x21)
                {
                    if (pos >= data.Length) break;
                    int label = data[pos++];
                    if (label == 0xF9)
                    {
                        int size = data[pos++];
                        if (size >= 4 && pos + 4 <= data.Length)
                        {
                            int control = data[pos];
                            disposal = (control >> 2) & 0x07;
                            bool useTransparency = (control & 0x01) != 0;
                            delayHundredths = ReadU16(data, pos + 1);
                            transparentIndex = useTransparency ? data[pos + 3] : -1;
                        }
                        pos += size;
                        if (pos < data.Length) pos++; // block terminator
                    }
                    else
                    {
                        if (pos >= data.Length) break;
                        int size = data[pos++];
                        while (size > 0 && pos < data.Length)
                        {
                            pos += size;
                            if (pos >= data.Length) break;
                            size = data[pos++];
                        }
                    }
                    continue;
                }
                if (block != 0x2C) break;

                int left = ReadU16(data, pos); pos += 2;
                int top = ReadU16(data, pos); pos += 2;
                int frameWidth = ReadU16(data, pos); pos += 2;
                int frameHeight = ReadU16(data, pos); pos += 2;
                if (pos >= data.Length) break;
                int framePacked = data[pos++];
                bool interlaced = (framePacked & 0x40) != 0;
                byte[] table = globalTable;
                if ((framePacked & 0x80) != 0)
                {
                    int size = 3 * (1 << ((framePacked & 0x07) + 1));
                    if (pos + size > data.Length) return null;
                    table = new byte[size];
                    Buffer.BlockCopy(data, pos, table, 0, size);
                    pos += size;
                }
                if (pos >= data.Length) break;
                int minCodeSize = data[pos++];
                byte[] compressed = ReadSubBlocks(data, ref pos);
                if (table == null || compressed == null || frameWidth <= 0 || frameHeight <= 0) continue;

                // Apply the previous frame's disposal before this one is drawn.
                if (pendingDisposal == 3 && restoreSnapshot != null)
                    Buffer.BlockCopy(restoreSnapshot, 0, canvas, 0, canvas.Length);
                else if (pendingDisposal == 2)
                    ClearRegion(canvas, width, height, pendingLeft, pendingTop, pendingWidth, pendingHeight);

                if (disposal == 3) restoreSnapshot = (byte[])canvas.Clone();

                int[] order = interlaced ? BuildInterlaceOrder(frameHeight) : null;
                byte[] indices = LzwDecode(compressed, minCodeSize, frameWidth * frameHeight);
                int pixel = 0;
                for (int y = 0; y < frameHeight; y++)
                {
                    int row = interlaced ? order[y] : y;
                    int canvasY = top + row;
                    for (int x = 0; x < frameWidth; x++, pixel++)
                    {
                        if (pixel >= indices.Length) break;
                        int colorIndex = indices[pixel];
                        if (colorIndex == transparentIndex) continue;
                        int cx = left + x;
                        if (cx < 0 || cx >= width || canvasY < 0 || canvasY >= height) continue;
                        int colorOffset = colorIndex * 3;
                        if (colorOffset + 2 >= table.Length) continue;
                        int target = (canvasY * width + cx) * 4;
                        canvas[target] = table[colorOffset];
                        canvas[target + 1] = table[colorOffset + 1];
                        canvas[target + 2] = table[colorOffset + 2];
                        canvas[target + 3] = 255;
                    }
                }

                image.Frames.Add((byte[])canvas.Clone());
                float delay = delayHundredths <= 0 ? 0.1f : delayHundredths * 0.01f;
                image.Delays.Add(delay);

                pendingDisposal = disposal;
                pendingLeft = left;
                pendingTop = top;
                pendingWidth = frameWidth;
                pendingHeight = frameHeight;
                disposal = 0;
                transparentIndex = -1;
                delayHundredths = 0;
            }
            if (image.Frames.Count == 0) return null;
            return image;
        }

        private static int[] BuildInterlaceOrder(int height)
        {
            var order = new int[height];
            int index = 0;
            int[] passes = { 8, 8, 4, 2 };
            int[] starts = { 0, 4, 2, 1 };
            for (int pass = 0; pass < 4; pass++)
                for (int y = starts[pass]; y < height; y += passes[pass])
                    order[index++] = y;
            return order;
        }

        private static void ClearRegion(byte[] canvas, int width, int height, int left, int top, int regionWidth, int regionHeight)
        {
            for (int y = 0; y < regionHeight; y++)
            {
                int canvasY = top + y;
                if (canvasY < 0 || canvasY >= height) continue;
                for (int x = 0; x < regionWidth; x++)
                {
                    int canvasX = left + x;
                    if (canvasX < 0 || canvasX >= width) continue;
                    int target = (canvasY * width + canvasX) * 4;
                    canvas[target] = 0;
                    canvas[target + 1] = 0;
                    canvas[target + 2] = 0;
                    canvas[target + 3] = 0;
                }
            }
        }

        private static byte[] ReadSubBlocks(byte[] data, ref int pos)
        {
            var buffer = new MemoryStream();
            while (pos < data.Length)
            {
                int size = data[pos++];
                if (size == 0) break;
                if (pos + size > data.Length) size = data.Length - pos;
                buffer.Write(data, pos, size);
                pos += size;
            }
            return buffer.ToArray();
        }

        private static byte[] LzwDecode(byte[] data, int minCodeSize, int pixelCount)
        {
            if (minCodeSize < 1 || minCodeSize > 11) return new byte[0];
            int clearCode = 1 << minCodeSize;
            int endCode = clearCode + 1;
            int codeSize = minCodeSize + 1;
            int codeMask = (1 << codeSize) - 1;
            int nextCode = endCode + 1;
            var prefix = new int[4096];
            var suffix = new byte[4096];
            var stack = new byte[4096];
            for (int i = 0; i < clearCode; i++) suffix[i] = (byte)i;
            var output = new byte[pixelCount];
            int outPos = 0;
            int bitBuffer = 0;
            int bitCount = 0;
            int readPos = 0;
            int previous = -1;
            while (outPos < pixelCount)
            {
                while (bitCount < codeSize)
                {
                    if (readPos >= data.Length) return output;
                    bitBuffer |= data[readPos++] << bitCount;
                    bitCount += 8;
                }
                int code = bitBuffer & codeMask;
                bitBuffer >>= codeSize;
                bitCount -= codeSize;
                if (code == clearCode)
                {
                    codeSize = minCodeSize + 1;
                    codeMask = (1 << codeSize) - 1;
                    nextCode = endCode + 1;
                    previous = -1;
                    continue;
                }
                if (code == endCode) break;
                int codeToWalk = code;
                int stackSize = 0;
                if (code >= nextCode)
                {
                    if (previous < 0) return output;
                    stack[stackSize++] = suffix[previous];
                    codeToWalk = previous;
                }
                while (codeToWalk >= clearCode)
                {
                    stack[stackSize++] = suffix[codeToWalk];
                    codeToWalk = prefix[codeToWalk];
                    if (stackSize >= stack.Length) return output;
                }
                byte first = (byte)codeToWalk;
                stack[stackSize++] = first;
                while (stackSize > 0 && outPos < pixelCount) output[outPos++] = stack[--stackSize];
                if (previous >= 0 && nextCode < 4096)
                {
                    prefix[nextCode] = previous;
                    suffix[nextCode] = first;
                    nextCode++;
                    if (nextCode == (1 << codeSize) && codeSize < 12)
                    {
                        codeSize++;
                        codeMask = (1 << codeSize) - 1;
                    }
                }
                previous = code;
            }
            return output;
        }

        private static int ReadU16(byte[] data, int offset) => data[offset] | (data[offset + 1] << 8);
    }
}
