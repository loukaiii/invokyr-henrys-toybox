using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Invokyr.Mods
{
    internal static class CheckpointStore
    {
        private const int MaxBytes = 2 * 1024 * 1024;
        private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, MaxDepth = 16 };

        // A collection unlock can rewrite the archive without changing the last shop.
        // Bind to the actual run entries and slot metadata, not the ZIP timestamps.
        private static string Anchor(string slot, string build)
        {
            using var zip = ZipFile.OpenRead(slot);
            string Stamp(string name)
            {
                var entry = zip.GetEntry(name);
                if (entry == null) return "-";
                if (entry.Length > MaxBytes) throw new InvalidDataException("Oversized slot entry.");
                using var input = entry.Open();
                using var hash = SHA256.Create();
                return Convert.ToHexString(hash.ComputeHash(input));
            }
            var meta = Stamp("meta");
            if (meta == "-") throw new InvalidDataException("No native slot metadata.");
            return $"event-1|{build}|{meta}|{Stamp("save")}|{Stamp("endless")}";
        }

        internal static void Write<T>(string slot, string build, T value) where T : class
        {
            var anchor = Anchor(slot, build);
            var payload = JsonSerializer.SerializeToUtf8Bytes(value, Json);
            if (payload.Length == 0 || payload.Length > MaxBytes) throw new InvalidDataException("Checkpoint too large.");
            string dest = slot + ".event";
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                {
                    writer.Write(anchor);
                    writer.Write(SHA256.HashData(payload));
                    writer.Write(payload);
                    writer.Flush();
                    stream.Flush(true);
                }
                File.Move(temp, dest, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static bool Matches(string slot, string header)
        {
            // Reuse the recorded game version. Only the format and the slot contents need to match.
            var parts = header.Split('|');
            return parts.Length == 5 && parts[1].Length > 0 && header == Anchor(slot, parts[1]);
        }

        internal static T Read<T>(string slot) where T : class
        {
            if (!File.Exists(slot + ".event") || !File.Exists(slot)) return null;
            using var stream = File.OpenRead(slot + ".event");
            if (stream.Length > MaxBytes + 1024) return null;
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (!Matches(slot, reader.ReadString())) return null;
            var digest = reader.ReadBytes(32);
            var bytes = reader.ReadBytes(MaxBytes + 1);
            if (bytes.Length == 0 || bytes.Length > MaxBytes || !SHA256.HashData(bytes).AsSpan().SequenceEqual(digest))
                throw new InvalidDataException("Incomplete event checkpoint.");
            return JsonSerializer.Deserialize<T>(bytes, Json);
        }

        internal static void Clear(string slot)
        {
            if (!string.IsNullOrEmpty(slot)) File.Delete(slot + ".event");
        }

        internal static bool AfterShop(string slot)
        {
            if (!File.Exists(slot + ".event") || !File.Exists(slot)) return false;
            string previous;
            using (var reader = new BinaryReader(File.OpenRead(slot + ".event")))
                previous = reader.ReadString();
            // AutoSave can return without writing. Keep the last recovery point in that case.
            if (Matches(slot, previous)) return false;
            Clear(slot);
            return true;
        }
    }
}
