using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using SherpaOnnx;

namespace VoxFloat.Audio;

internal static class ModelCatalog
{
    public const string DefaultId = "bilingual";
    private const string Hub = "https://huggingface.co/csukuangfj/";
    private const string KwsFolder = "sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20";

    public static ModelPack Default { get; } = new(DefaultId, "中英混合 · Zipformer",
        "随包提供，适合中英混说，支持解码热词加权。", ReadChecksums());

    public static IReadOnlyList<ModelPack> Speech { get; } =
    [
        Default,
        new("zh-2025", "普通话 · Zipformer Large",
            "2025 中文专用模型，适合普通话。支持读音检测和词库纠正。",
            [
                new("encoder.int8.onnx", 161141793, "5AC51E27981BB4DAB01BB9BE4958453BA50C3B61C063DDDA0EAB23FD3671AA4F"),
                new("decoder.onnx", 5165083, "06522AD63CEC0FDF6809F4E1DB9BB4F7D710C34582E3B35DB62AC60ECCAFAC7E"),
                new("joiner.int8.onnx", 1033416, "B34584DC6F561089E1D747FEDEBB3765F2CAA72C927EF54D7CA55E5AE40A814B"),
                new("tokens.txt", 20628, "6193C7EA1C96D0D9A1E9652789B40D13A8A913B434A5451E93158F5A09FD6652")
            ],
            Hub + "sherpa-onnx-streaming-zipformer-zh-int8-2025-06-30/resolve/a65c41b60ff6b0a4da38b0e64eabf038861c2318/"),
        new("en-20m", "英语轻量 · Zipformer 20M",
            "适合纯英文和较低资源占用。支持读音检测和词库纠正。",
            [
                new("encoder-epoch-99-avg-1.int8.onnx", 42845182, "3810755CE7C3AB26B42A8BCF39D191308FA27FB0F53358823BA46141D03B7EB3"),
                new("decoder-epoch-99-avg-1.onnx", 2092272, "45A7F940ECFB53D89FA270AD11B88B961E53A317203EB24B1C8E95ED208B0F30"),
                new("joiner-epoch-99-avg-1.onnx", 1026462, "343E17DFFA4F386CA206E00D3C406908F68F473C3D35968D6C3CDDD5B8559A94"),
                new("tokens.txt", 5048, "49E3C2646595FD907228B3C6787069658F67B17377C60AEB8619C4551B2316FB")
            ],
            Hub + "sherpa-onnx-streaming-zipformer-en-20M-2023-02-17/resolve/d42f2d9f7ca24806fb667456a18a9f1b60f70d16/")
    ];

    public static ModelPack Kws { get; } = new("kws-zh-en", "中英读音 · Zipformer 3M",
        "与主模型并行检测指定关键词，下载后可离线使用。",
        [
            new("encoder-epoch-13-avg-2-chunk-8-left-64.int8.onnx", 4600657, "2CA84D6BFE73E1EA3C9C49F600F7CAD1C9DDD423C53C906B8BFE802444DD78D5"),
            new("decoder-epoch-13-avg-2-chunk-8-left-64.onnx", 759829, "63A22DD60F40FFF082AC3E09AFA507F6787DA36DF76DED2FBE145FA233E22C21"),
            new("joiner-epoch-13-avg-2-chunk-8-left-64.onnx", 338154, "76F7A24ED0C08633AF14B2EE377F747AF880D3B65EEBA2CD3F31F3380FB73E8D"),
            new("tokens.txt", 1928, "2D3F32311F9B692B964DA3C90E830258D3E78E013CB0C992DBFB15CD5A1A71B0"),
            new("en.phone", 3330061, "F7000EC3A90544C0C7C16090D8951779C2B322E14DAD5006290F498567D439EA")
        ],
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/",
        new(KwsFolder + ".tar.bz2", 32885699, "68447F4FBC67E70EEE3A93961F36E81E98F47AEF73CE7E7CA00885C6CD3616A6"));

    // Treat saved settings as an identifier, never as a path or URL.
    public static ModelPack Resolve(string? id) => Speech.FirstOrDefault(m => m.Id == id) ?? Default;

    internal static string Root => Environment.GetEnvironmentVariable("VOXFLOAT_MODEL_ROOT") is { } path
        && Path.IsPathFullyQualified(path) ? Path.GetFullPath(path)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoxFloat", "models");

    private static ModelFile[] ReadChecksums()
    {
        using var stream = typeof(ModelCatalog).Assembly.GetManifestResourceStream("VoxFloat.ModelChecksums.json")
            ?? throw new InvalidDataException("缺少内置模型清单。");
        var hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException("无法读取内置模型清单。");
        return hashes.Select(pair => new ModelFile(pair.Key, 0, pair.Value)).ToArray();
    }
}

internal sealed record ModelFile(string Name, long Bytes, string Sha256);

internal sealed class ModelPack(string id, string name, string description, ModelFile[] files,
    string? source = null, ModelFile? archive = null)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly SemaphoreSlim _operation = new(1, 1);

    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public bool BuiltIn => source is null;
    public long DownloadBytes => archive?.Bytes ?? files.Sum(f => f.Bytes);
    public string Folder => BuiltIn ? Path.Combine(AppContext.BaseDirectory, "models")
        : Path.Combine(ModelCatalog.Root, Id);
    public string Encoder => Network("encoder");
    public string Decoder => Network("decoder");
    public string Joiner => Network("joiner");
    public string Tokens => PathOf("tokens.txt");
    public string BpeVocab => BuiltIn ? PathOf("bpe.vocab") : "";
    public string ModelingUnit => BuiltIn ? "cjkchar+bpe" : "cjkchar";

    public string PathOf(string fileName)
    {
        if (!files.Any(f => f.Name == fileName)) throw new ArgumentException("不在模型清单中的文件。", nameof(fileName));
        return Path.Combine(Folder, fileName);
    }

    internal string NetworkFile(string prefix) => files.Single(f => f.Name.StartsWith(prefix, StringComparison.Ordinal)).Name;
    private string Network(string prefix) => PathOf(NetworkFile(prefix));

    // Fast UI check only. Native initialization must call Verify() first.
    public bool Installed
    {
        get
        {
            try
            {
                return files.All(f => new FileInfo(PathOf(f.Name)) is { Exists: true } info &&
                    (BuiltIn || info.Length == f.Bytes));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public void Verify()
    {
        foreach (var file in files)
        {
            try
            {
                using var data = File.OpenRead(PathOf(file.Name));
                if ((BuiltIn || data.Length == file.Bytes) &&
                    Convert.ToHexString(SHA256.HashData(data)) == file.Sha256) continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException(InvalidFile(file), ex);
            }
            throw new InvalidDataException(InvalidFile(file));
        }
    }

    private string InvalidFile(ModelFile file) => $"{Name} 的 {file.Name} 缺失或校验失败。" +
        (BuiltIn ? "请重新获取随包 models 目录。" : "请在模型管理中重新下载。");

    public void Configure(ref OnlineRecognizerConfig config)
    {
        config.ModelConfig.Transducer.Encoder = Encoder;
        config.ModelConfig.Transducer.Decoder = Decoder;
        config.ModelConfig.Transducer.Joiner = Joiner;
        config.ModelConfig.Tokens = Tokens;
        config.ModelConfig.ModelingUnit = ModelingUnit;
        config.ModelConfig.BpeVocab = BpeVocab;
    }

    // Single-language packs lack a matching BPE vocabulary. Never feed the bundled model's
    // tokens into a different decoder. The independent keyword spotter works with any ASR.
    public string FilterHotwords(string hotwords) => BuiltIn ? hotwords : "";

    public Task DownloadAsync(IProgress<double>? progress, CancellationToken token)
        => DownloadAsync(Client, progress, token);

    internal async Task DownloadAsync(HttpClient client, IProgress<double>? progress, CancellationToken token)
    {
        if (source is null) throw new InvalidOperationException("内置模型无需下载。");
        if (!await _operation.WaitAsync(0, token).ConfigureAwait(false)) throw new InvalidOperationException("该模型正在处理。");
        try
        {
            var target = Folder;
            var staging = target + ".partial-" + Guid.NewGuid().ToString("N");
            var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            if (archive != null && !File.Exists(tar))
                throw new InvalidOperationException("下载读音模型需要 Windows 自带的 tar.exe，请修复系统组件后重试。");
            Directory.CreateDirectory(staging);
            try
            {
                progress?.Report(0);
                long received = 0;
                foreach (var file in archive is null ? files : [archive])
                {
                    await FetchAsync(client, source + file.Name, staging, file, received, progress, token).ConfigureAwait(false);
                    received += file.Bytes;
                }
                if (archive != null)
                    await ExtractAsync(tar, staging, archive, token).ConfigureAwait(false);

                token.ThrowIfCancellationRequested();
                // Commit only after every file passed integrity checks. A repair preserves unrelated files.
                if (!Directory.Exists(target)) Directory.Move(staging, target);
                else
                {
                    CheckFolder(target);
                    foreach (var file in files)
                        File.Move(Path.Combine(staging, file.Name), Path.Combine(target, file.Name), true);
                }
                progress?.Report(1);
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    if (archive != null) File.Delete(Path.Combine(staging, archive.Name));
                    RemoveFiles(staging);
                }
            }
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("模型下载超时，请检查网络后重试。", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new IOException($"无法从 {new Uri(source).Host} 下载模型，请检查网络后重试。", ex);
        }
        finally { _operation.Release(); }
    }

    private async Task FetchAsync(HttpClient client, string url, string staging, ModelFile file, long received,
        IProgress<double>? progress, CancellationToken token)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps ||
            response.Content.Headers.ContentLength is long size && size != file.Bytes)
            throw new InvalidDataException(InvalidFile(file));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(Path.Combine(staging, file.Name), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        long count = 0, nextUpdate = 0;
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            int read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
            if (count > file.Bytes) throw new InvalidDataException(InvalidFile(file));
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            if (count >= nextUpdate)
            {
                progress?.Report((received + count) * .99 / DownloadBytes);
                nextUpdate = count + DownloadBytes / 200;
            }
        }
        if (count != file.Bytes || Convert.ToHexString(hash.GetHashAndReset()) != file.Sha256)
            throw new InvalidDataException(InvalidFile(file));
    }

    private async Task ExtractAsync(string tar, string staging, ModelFile bundle, CancellationToken token)
    {
        // Only extract pinned assets from the verified archive. No shell, PATH search or user-supplied arguments.
        var info = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = staging };
        info.ArgumentList.Add("-xf");
        info.ArgumentList.Add(bundle.Name);
        info.ArgumentList.Add("--strip-components=1");
        foreach (var file in files) info.ArgumentList.Add(bundle.Name[..^8] + "/" + file.Name);
        using var process = Process.Start(info) ?? throw new IOException("无法启动系统解压工具。");
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync().ConfigureAwait(false);
            throw;
        }
        if (process.ExitCode != 0) throw new InvalidDataException("读音模型解压失败，请检查磁盘空间后重试。");
        File.Delete(Path.Combine(staging, bundle.Name));
        foreach (var file in files)
        {
            using var data = File.OpenRead(Path.Combine(staging, file.Name));
            if (data.Length != file.Bytes || Convert.ToHexString(await SHA256.HashDataAsync(data, token).ConfigureAwait(false)) != file.Sha256)
                throw new InvalidDataException(InvalidFile(file));
        }
    }

    public void Delete()
    {
        if (BuiltIn) throw new InvalidOperationException("内置模型不可移除。");
        if (!_operation.Wait(0)) throw new InvalidOperationException("请先取消模型下载。");
        try
        {
            var folder = Folder;
            if (Directory.Exists(folder)) RemoveFiles(folder);
        }
        finally { _operation.Release(); }
    }

    private static void CheckFolder(string folder)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("模型目录是链接，无法覆盖或移除。");
    }

    private void RemoveFiles(string folder)
    {
        CheckFolder(folder);
        foreach (var file in files) File.Delete(Path.Combine(folder, file.Name));
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
