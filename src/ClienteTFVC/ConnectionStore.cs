using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ClienteTFVC;

internal sealed record ConnectionSettings(string Url, int Authentication, string Username, string Secret, string? LastProjectId = null);

internal static class ConnectionStore
{
    private const string Service = "ClienteTFVC.Connection";
    private const string Account = "default";
    private static readonly byte[] ServiceBytes = Encoding.UTF8.GetBytes(Service);
    private static readonly byte[] AccountBytes = Encoding.UTF8.GetBytes(Account);

    public static Task<ConnectionSettings?> LoadAsync() => Task.Run(() =>
    {
        var value = OperatingSystem.IsMacOS() ? MacRead() : OperatingSystem.IsWindows() ? WindowsRead() : OperatingSystem.IsLinux() ? LinuxRead() : throw new PlatformNotSupportedException();
        return value is null ? null : JsonSerializer.Deserialize<ConnectionSettings>(value);
    });

    public static Task SaveAsync(ConnectionSettings settings) => Task.Run(() =>
    {
        var value = JsonSerializer.Serialize(settings);
        if (OperatingSystem.IsMacOS()) MacWrite(value);
        else if (OperatingSystem.IsWindows()) WindowsWrite(value);
        else if (OperatingSystem.IsLinux()) LinuxWrite(value);
        else throw new PlatformNotSupportedException();
    });

    private static string? MacRead()
    {
        var result = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)AccountBytes.Length, AccountBytes, out var length, out var data, out var item);
        if (result == -25300) return null;
        if (result != 0) throw new InvalidOperationException($"Não foi possível acessar as Chaves do macOS (código {result}).");
        try { var bytes = new byte[length]; Marshal.Copy(data, bytes, 0, bytes.Length); return Encoding.UTF8.GetString(bytes); }
        finally { SecKeychainItemFreeContent(IntPtr.Zero, data); if (item != IntPtr.Zero) CFRelease(item); }
    }

    private static void MacWrite(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var result = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)AccountBytes.Length, AccountBytes, out _, out var data, out var item);
        if (result == 0)
        {
            try { result = SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)bytes.Length, bytes); }
            finally { SecKeychainItemFreeContent(IntPtr.Zero, data); CFRelease(item); }
        }
        else if (result == -25300)
        {
            result = SecKeychainAddGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)AccountBytes.Length, AccountBytes, (uint)bytes.Length, bytes, out item);
            if (item != IntPtr.Zero) CFRelease(item);
        }
        if (result != 0) throw new InvalidOperationException($"Não foi possível salvar nas Chaves do macOS (código {result}).");
    }

    private static string? WindowsRead()
    {
        if (!CredRead(Service, 1, 0, out var ptr))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == 1168) return null;
            throw new System.ComponentModel.Win32Exception(error);
        }
        try { var credential = Marshal.PtrToStructure<Credential>(ptr); var bytes = new byte[credential.CredentialBlobSize]; Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length); return Encoding.UTF8.GetString(bytes); }
        finally { CredFree(ptr); }
    }

    private static void WindowsWrite(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > 2560) throw new InvalidOperationException("Os dados de conexão excedem o limite do Gerenciador de Credenciais do Windows.");
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential { Type = 1, TargetName = Service, CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = 2, UserName = Account };
            if (!CredWrite(ref credential, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    private static string? LinuxRead() => RunSecretTool(["lookup", "service", Service, "account", Account], null, true);
    private static void LinuxWrite(string value) => RunSecretTool(["store", "--label=Cliente TFVC", "service", Service, "account", Account], value, false);
    private static string? RunSecretTool(string[] args, string? input, bool allowNotFound)
    {
        var start = new ProcessStartInfo("secret-tool") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar secret-tool.");
        if (input is not null) process.StandardInput.Write(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            if (allowNotFound && process.ExitCode == 1 && string.IsNullOrWhiteSpace(error)) return null;
            throw new InvalidOperationException($"Não foi possível acessar o cofre de senhas do Linux: {error.Trim()}");
        }
        return output.TrimEnd('\r', '\n');
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr buffer);
    [DllImport("/System/Library/Frameworks/Security.framework/Security")] private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, out uint passwordLength, out IntPtr passwordData, out IntPtr item);
    [DllImport("/System/Library/Frameworks/Security.framework/Security")] private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, uint passwordLength, byte[] password, out IntPtr item);
    [DllImport("/System/Library/Frameworks/Security.framework/Security")] private static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attributes, uint length, byte[] data);
    [DllImport("/System/Library/Frameworks/Security.framework/Security")] private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern void CFRelease(IntPtr value);
}
