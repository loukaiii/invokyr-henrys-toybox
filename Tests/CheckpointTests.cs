using System;
using System.IO;
using System.IO.Compression;

namespace Invokyr.Mods.Tests
{
    internal static class CheckpointTests
    {
        private const string Build = "0.45.5";

        private static void WriteSlot(string path, string meta, string collection, string shop = null, string rank = null)
        {
            using var file = File.Create(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            void Entry(string name, string content)
            {
                if (content == null) return;
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            Entry("meta", meta);
            Entry("collection", collection);
            Entry("save", shop);
            Entry("endless", rank);
        }

        internal static void Run(Action<bool, string> check)
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string path = Path.Combine(dir, "host.sav");
                string recovery = path + ".event";
                string Read() => CheckpointStore.Read<string>(path);

                check(Read() == null, "missing native file");
                WriteSlot(path, "a", "empty");
                check(Read() == null, "vanilla slot");
                var original = File.ReadAllBytes(path);
                CheckpointStore.Write(path, "0.45.4", "first");
                check(Read() == "first", "first board from an earlier game version");
                string header;
                using (var reader = new BinaryReader(File.OpenRead(recovery))) header = reader.ReadString();
                check(header.StartsWith("event-1|0.45.4|", StringComparison.Ordinal), "checkpoint records source build");
                using (var writer = new BinaryWriter(File.OpenWrite(recovery)))
                    writer.Write(header.Replace("event-1|", "event-2|"));
                check(Read() == null, "unsupported checkpoint schema");
                CheckpointStore.Write(path, Build, "second");
                check(Read() == "second" && original.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "next draw");
                try { CheckpointStore.Write(path, Build, new string('x', 2100000)); }
                catch (InvalidDataException) { }
                check(Read() == "second", "oversized write leaves prior checkpoint");
                using (File.Open(recovery, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { CheckpointStore.Write(path, Build, "blocked"); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                check(Read() == "second" && Directory.GetFiles(dir, "*.tmp").Length == 0, "locked destination");
                WriteSlot(path, "a", "unlock");
                CheckpointStore.AfterShop(path);
                check(Read() == "second", "collection rewrite or failed shop autosave");
                WriteSlot(path, "a", "unlock", "shop");
                check(Read() == null, "first shop");
                CheckpointStore.AfterShop(path);
                check(!File.Exists(recovery), "new shop retires old checkpoint");
                CheckpointStore.Write(path, Build, "third");
                WriteSlot(path, "b", "unlock", "shop");
                check(Read() == null, "slot replaced");
                WriteSlot(path, "a", "unlock", "charged");
                check(Read() == null, "shop balance changed");
                WriteSlot(path, "a", "unlock", "shop", "endless");
                check(Read() == null, "mode changed");
                CheckpointStore.Write(path, Build, "fourth");
                check(Read() == "fourth", "endless round trip");
                WriteSlot(path, "a", "unlock", "shop", "next");
                check(Read() == null, "endless advanced");
                CheckpointStore.Write(path, Build, "fifth");
                var bytes = File.ReadAllBytes(recovery);
                bytes[^1] ^= 1;
                File.WriteAllBytes(recovery, bytes);
                bool rejected = false;
                try { Read(); }
                catch (InvalidDataException) { rejected = true; }
                check(rejected, "corruption");
                CheckpointStore.Clear(path);
                check(Read() == null && File.Exists(path), "retire keeps slot");
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
