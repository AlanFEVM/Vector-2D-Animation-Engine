using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Shared by Windows PowerShell's Add-Type and the .NET Framework bootstrap.
namespace VectorAnimationEngine.DistributionLauncher
{
    public static class PayloadCompression
    {
        private const uint Lzms = 5;
        private const int InsufficientBuffer = 122;
        private const int MaximumArchiveBytes = 68 * 1024 * 1024;

#if !NETFRAMEWORK
        // Packaging runs under Add-Type. The distributed bootstrap only needs the reader.
        private const int CompressBlockSize = 1;
        private const uint ArchiveBlockBytes = 16 * 1024 * 1024;

        public static byte[] CompressArchive(MemoryStream archive, string cachePath, out bool reused)
        {
            if (archive.Length == 0 || archive.Length > MaximumArchiveBytes)
                throw new InvalidDataException("Invalid application archive size.");
            // Validate the decoded cache against the complete ZIP, including metadata and tools.
            reused = false;
            try
            {
                var file = new FileInfo(cachePath);
                if (file.Exists && file.Length > 0 && file.Length <= MaximumArchiveBytes)
                {
                    var cached = File.ReadAllBytes(cachePath);
                    var decoded = DecompressBuffer(cached);
                    using (var sha = SHA256.Create())
                    {
                        if (decoded.Length == archive.Length && sha.ComputeHash(decoded)
                            .SequenceEqual(sha.ComputeHash(archive.GetBuffer(), 0, (int)archive.Length)))
                        {
                            reused = true;
                            return cached;
                        }
                    }
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            var result = CompressBuffer(archive.GetBuffer(), (int)archive.Length);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                File.WriteAllBytes(cachePath, result);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        private static byte[] CompressBuffer(byte[] archive, int count)
        {
            IntPtr handle;
            if (!CreateCompressor(Lzms, IntPtr.Zero, out handle)) throw new Win32Exception();
            try
            {
                // Keep the editor and its dependencies in a shared LZMS block.
                // The Windows compression stream carries the block size for the reader.
                uint blockBytes = ArchiveBlockBytes;
                if (!SetCompressorInformation(handle, CompressBlockSize, ref blockBytes, (UIntPtr)sizeof(uint)))
                    throw new Win32Exception();
                UIntPtr length = (UIntPtr)count;
                UIntPtr required;
                if (Compress(handle, archive, length, new byte[0], UIntPtr.Zero, out required)
                    || Marshal.GetLastWin32Error() != InsufficientBuffer) throw new Win32Exception();
                var result = new byte[checked((int)required.ToUInt64())];
                UIntPtr written;
                if (!Compress(handle, archive, length, result, required, out written)) throw new Win32Exception();
                Array.Resize(ref result, checked((int)written.ToUInt64()));
                return result;
            }
            finally { CloseCompressor(handle); }
        }
#endif

        internal static Stream OpenArchive(Stream payload)
        {
            using (var reader = new BinaryReader(payload))
            {
                var input = reader.ReadBytes(checked((int)payload.Length));
                return new MemoryStream(DecompressBuffer(input), false);
            }
        }

        private static byte[] DecompressBuffer(byte[] input)
        {
            IntPtr handle;
            if (!CreateDecompressor(Lzms, IntPtr.Zero, out handle)) throw new Win32Exception();
            try
            {
                UIntPtr length = (UIntPtr)input.Length;
                UIntPtr required;
                if (Decompress(handle, input, length, new byte[0], UIntPtr.Zero, out required)
                    || Marshal.GetLastWin32Error() != InsufficientBuffer
                    || required.ToUInt64() == 0 || required.ToUInt64() > MaximumArchiveBytes)
                    throw new InvalidDataException("Invalid compressed application payload.");
                var archive = new byte[(int)required.ToUInt64()];
                UIntPtr written;
                if (!Decompress(handle, input, length, archive, required, out written) || written != required)
                    throw new InvalidDataException("Incomplete compressed application payload.");
                return archive;
            }
            finally { CloseDecompressor(handle); }
        }

#if !NETFRAMEWORK
        [DllImport("cabinet.dll", SetLastError = true)]
        private static extern bool CreateCompressor(uint algorithm, IntPtr allocator, out IntPtr handle);
        [DllImport("cabinet.dll", SetLastError = true)]
        private static extern bool SetCompressorInformation(IntPtr handle, int informationClass,
            ref uint value, UIntPtr size);
        [DllImport("cabinet.dll", SetLastError = true)]
        private static extern bool Compress(IntPtr handle, byte[] source, UIntPtr length,
            [Out] byte[] destination, UIntPtr capacity, out UIntPtr written);
        [DllImport("cabinet.dll")]
        private static extern bool CloseCompressor(IntPtr handle);
#endif
        [DllImport("cabinet.dll", SetLastError = true)]
        private static extern bool CreateDecompressor(uint algorithm, IntPtr allocator, out IntPtr handle);
        [DllImport("cabinet.dll", SetLastError = true)]
        private static extern bool Decompress(IntPtr handle, byte[] source, UIntPtr length,
            [Out] byte[] destination, UIntPtr capacity, out UIntPtr written);
        [DllImport("cabinet.dll")]
        private static extern bool CloseDecompressor(IntPtr handle);
    }
}
