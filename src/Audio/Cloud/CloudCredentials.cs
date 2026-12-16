using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VoxFloat.Audio.Cloud;

internal static class CloudCredentials
{
    private const int Generic = 1, PersistLocalMachine = 2, NotFound = 1168;
    private const int MinLength = 20, MaxLength = 1024;

    public static bool IsValid(string key) => key is { Length: >= MinLength and <= MaxLength }
        && key.All(c => c is >= '!' and <= '~');

    private static string Target(string providerId)
    {
        // Credential Manager compares names without regard to case.
        if (providerId is not { Length: >= 1 and <= 64 } || providerId[0] == '-' ||
            !providerId.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
            throw new ArgumentException("无效的云端识别服务标识。", nameof(providerId));
        return "VoxFloat/ASR/" + providerId;
    }

    public static bool Exists(string providerId) => TryRead(providerId, false, out _);

    public static string Read(string providerId)
    {
        TryRead(providerId, true, out var key);
        return key;
    }

    private static bool TryRead(string providerId, bool includeKey, out string key)
    {
        key = "";
        if (!CredRead(Target(providerId), Generic, 0, out var buffer))
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == NotFound) return false;
            throw new Win32Exception(error, "无法读取 Windows 凭据。");
        }

        NativeCredential entry = default;
        try
        {
            entry = Marshal.PtrToStructure<NativeCredential>(buffer);
            // Only copy a key into managed memory when starting a session.
            if (!includeKey) return true;
            int length = entry.BlobSize / sizeof(char);
            if (entry.Blob != 0 && length is >= MinLength and <= MaxLength && entry.BlobSize % sizeof(char) == 0)
            {
                var value = Marshal.PtrToStringUni(entry.Blob, length)!;
                if (IsValid(value))
                {
                    key = value;
                    return true;
                }
            }
            throw new InvalidDataException("保存的 API Key 格式无效，请重新保存。");
        }
        finally
        {
            // CredRead returns a byte-counted blob with no required null terminator.
            if (entry.Blob != 0)
                for (int i = 0; i < entry.BlobSize; i++) Marshal.WriteByte(entry.Blob, i, 0);
            CredFree(buffer);
        }
    }

    public static void Save(string providerId, string key)
    {
        if (!IsValid(key)) throw new ArgumentException("API Key 格式无效。", nameof(key));
        var entry = new NativeCredential
        {
            Type = Generic,
            TargetName = Target(providerId),
            UserName = providerId,
            Persist = PersistLocalMachine,
            BlobSize = key.Length * sizeof(char),
            Blob = Marshal.StringToCoTaskMemUni(key)
        };
        try
        {
            if (!CredWrite(ref entry, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "无法保存 Windows 凭据。");
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(entry.Blob); }
    }

    public static void Delete(string providerId)
    {
        if (CredDelete(Target(providerId), Generic, 0)) return;
        int error = Marshal.GetLastPInvokeError();
        if (error != NotFound) throw new Win32Exception(error, "无法删除 Windows 凭据。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public int Flags, Type;
        public string? TargetName;
        public nint Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public nint Blob;
        public int Persist, AttributeCount;
        public nint Attributes, TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out nint credential);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite([In] ref NativeCredential credential, int flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint buffer);
}
