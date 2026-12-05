using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DoomLauncher.WinUI.Services;
using SharpCompress.Compressors.Deflate;

internal static class PackageArchiveReferenceTests
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("dl667-hybrid-");
        try
        {
            byte[] data = [1, 2, 3, 4];
            var crc = new CRC32();
            crc.SlurpBlock(data, 0, data.Length);
            var reference = new PackageArchiveReference(7, "levels/example.zip", Convert.ToHexString(SHA256.HashData(data)),
                data.Length, unchecked((uint)crc.Crc32Result));
            var key = reference.MemberName("entries/0001", "example.zip");
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            {
                using var stream = zip.CreateEntry(key).Open();
                await JsonSerializer.SerializeAsync(stream, reference);
            }
            if (!PackageArchiveReference.TryMember(key.Split('/'), out var member) || member != new PackageMember(data.Length, reference.Crc32))
                throw new Exception("Discover must count a reference using the original archive fingerprint.");
            memory.Position = 0;
            using var read = new ZipArchive(memory, ZipArchiveMode.Read);
            if (await PackageArchiveReference.ReadAsync(read, key, reference.Id, default) != reference)
                throw new Exception("Reference round-trip failed.");
            foreach (var path in new[] { "../levels/test.zip", "https://example.com/a.zip", "maps/%2f.zip", "/levels/test.zip", "a.zip?x=1" })
                if (PackageArchiveReference.ValidPath(path)) throw new Exception("Invalid archive path accepted.");
            var target = Path.Combine(root.FullName, "example.zip");
            using var client = new HttpClient(new Mirror(data));
            await reference.FetchAsync(new Uri("https://first.example/"), target, default, client);
            if (!await reference.MatchesAsync(target, default)) throw new Exception("Mirror fallback failed.");
            try
            {
                await (reference with { Sha256 = new string('0',64) }).FetchAsync(new Uri("https://first.example/"), null, default, client);
                throw new Exception("Incorrect hash accepted.");
            }
            catch (IOException) { }
            Console.WriteLine("PASS hybrid package lookup, checksum verification and mirror fallback");
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class Mirror(byte[] correct) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.RequestUri!.Host == "first.example" ? new byte[correct.Length] : correct)
            });
    }
}
