using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using VoxFloat.Audio;

internal static class ModelCatalogChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Model check failed: " + message);
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    public static void Run()
    {
        var builtIn = ModelCatalog.Default;
        Check(ModelCatalog.Resolve(null) == builtIn && ModelCatalog.Resolve("../unknown") == builtIn &&
            ModelCatalog.Resolve(ModelCatalog.Kws.Id) == builtIn, "settings cannot supply a model path or select KWS as ASR");
        Check(builtIn.BuiltIn && builtIn.DownloadBytes == 0 && builtIn.FilterHotwords("字幕") == "字幕", "bundled hotwords");
        Expect<InvalidOperationException>(builtIn.Delete);
        Expect<ArgumentException>(() => builtIn.PathOf("../tokens.txt"));

        InTemporaryRoot(() =>
        {
            foreach (var pack in ModelCatalog.Speech.Where(m => !m.BuiltIn))
            {
                Check(ModelCatalog.Resolve(pack.Id) == pack && !pack.Installed && pack.DownloadBytes > 0,
                    "separate optional speech packs");
                Check(pack.FilterHotwords("字幕") == "" && pack.BpeVocab == "", "no mismatched BPE");
                Expect<InvalidDataException>(pack.Verify);
            }
            var data = "model"u8.ToArray();
            var packFile = new ModelFile("tokens.txt", data.Length, Convert.ToHexString(SHA256.HashData(data)));
            var model = new ModelPack("fixture", "本地测试", "", [packFile], "https://models.invalid/");
            var handler = new FixtureHandler(data);
            using var client = new HttpClient(handler);
            void Download(IProgress<double>? progress = null, CancellationToken token = default)
                => model.DownloadAsync(client, progress, token).GetAwaiter().GetResult();
            try
            {
                handler.Content = [];
                Expect<InvalidDataException>(() => Download());
                Check(!model.Installed && !Directory.EnumerateFileSystemEntries(ModelCatalog.Root).Any(), "reject truncation");

                handler.Content = data;
                using var cancel = new CancellationTokenSource();
                Expect<OperationCanceledException>(() => Download(new InlineProgress(p =>
                {
                    if (p > 0 && p < 1) cancel.Cancel();
                }), cancel.Token));
                Check(!model.Installed && !Directory.EnumerateFileSystemEntries(ModelCatalog.Root).Any(), "cancel staging");

                List<double> updates = [];
                Download(new InlineProgress(updates.Add));
                Check(model.Installed && updates[0] == 0 && updates[^1] == 1 && updates.SequenceEqual(updates.Order()),
                    "verified install with ordered progress");
                model.Verify();
                File.WriteAllText(Path.Combine(model.Folder, "user.txt"), "unrelated");
                handler.Content = "wrong"u8.ToArray();
                Expect<InvalidDataException>(() => Download());
                model.Verify(); // A bad replacement must preserve the working copy.
                File.WriteAllBytes(model.Tokens, handler.Content);
                Expect<InvalidDataException>(model.Verify);
                handler.Content = data;
                Download();
                model.Verify();
                model.Delete();
                Check(!model.Installed && File.ReadAllText(Path.Combine(model.Folder, "user.txt")) == "unrelated",
                    "remove only model files");
            }
            finally
            {
                if (Directory.Exists(model.Folder)) File.Delete(Path.Combine(model.Folder, "user.txt"));
                model.Delete();
            }
        });
        Console.WriteLine("Model catalog, integrity, cancellation, repair and removal OK");
    }

    // Explicit opt-in only. Never download into or delete the user's actual model library.
    public static void Online()
    {
        InTemporaryRoot(() =>
        {
            foreach (var pack in ModelCatalog.Speech.Append(ModelCatalog.Kws).Where(pack => !pack.BuiltIn))
            {
                try
                {
                    pack.DownloadAsync(null, default).GetAwaiter().GetResult();
                    Check(pack.Installed, pack.Id);
                    pack.Verify();
                    Console.WriteLine($"Verified {pack.Id} ({pack.DownloadBytes:N0} bytes)");
                }
                finally { pack.Delete(); }
            }
        });
    }

    private static void InTemporaryRoot(Action test)
    {
        const string key = "VOXFLOAT_MODEL_ROOT";
        string? previous = Environment.GetEnvironmentVariable(key);
        var root = Directory.CreateTempSubdirectory("VoxFloat 模型测试-");
        try
        {
            Environment.SetEnvironmentVariable(key, root.FullName);
            Check(ModelCatalog.Root == root.FullName, "isolated download directory");
            test();
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, previous);
            root.Delete();
        }
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class FixtureHandler(byte[] content) : HttpMessageHandler
    {
        public byte[] Content { get; set; } = content;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.RequestUri == new Uri("https://models.invalid/tokens.txt"), "pinned file URL");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request, Content = new ByteArrayContent(Content)
            });
        }
    }
}
