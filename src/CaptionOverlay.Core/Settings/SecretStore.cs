using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CaptionOverlay.Core.Settings;

/// <summary>
/// Stores secrets (API keys) encrypted with AES-GCM in a file separate
/// from settings.json; the key lives in a user-only file (mode 600) next to it. Values are never logged.
/// </summary>
public sealed class SecretStore
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly string _path;
    private readonly Lock _gate = new();

    public SecretStore(string? path = null)
    {
        _path = path ?? AppPaths.SecretsFile;
    }

    public static string ApiKeyName(string provider) => $"api-key:{provider}";

    public string? Get(string name)
    {
        lock (_gate)
        {
            return ReadAll().GetValueOrDefault(name);
        }
    }

    public void Set(string name, string? value)
    {
        lock (_gate)
        {
            var all = ReadAll();
            if (string.IsNullOrEmpty(value))
            {
                all.Remove(name);
            }
            else
            {
                all[name] = value;
            }
            WriteAll(all);
        }
    }

    private Dictionary<string, string> ReadAll()
    {
        if (!File.Exists(_path))
        {
            return [];
        }
        try
        {
            byte[] blob = File.ReadAllBytes(_path);
            byte[] plain = new byte[blob.Length - NonceSize - TagSize];
            using var aes = new AesGcm(LoadKey(create: false), TagSize);
            aes.Decrypt(blob.AsSpan(0, NonceSize), blob.AsSpan(NonceSize, plain.Length), blob.AsSpan(NonceSize + plain.Length, TagSize), plain);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(plain)) ?? [];
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or ArgumentException)
        {
            // Missing key or corrupted: behave as empty.
            return [];
        }
    }

    private void WriteAll(Dictionary<string, string> values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        byte[] plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values));
        byte[] blob = new byte[NonceSize + plain.Length + TagSize];
        RandomNumberGenerator.Fill(blob.AsSpan(0, NonceSize));
        using (var aes = new AesGcm(LoadKey(create: true), TagSize))
        {
            aes.Encrypt(blob.AsSpan(0, NonceSize), plain, blob.AsSpan(NonceSize, plain.Length), blob.AsSpan(NonceSize + plain.Length, TagSize));
        }
        string tmp = _path + ".tmp";
        File.WriteAllBytes(tmp, blob);
        File.Move(tmp, _path, overwrite: true);
        CryptographicOperations.ZeroMemory(plain);
    }

    private byte[] LoadKey(bool create)
    {
        string keyPath = _path + ".key";
        if (File.Exists(keyPath))
        {
            return File.ReadAllBytes(keyPath);
        }
        if (!create)
        {
            throw new CryptographicException("No key");
        }
        byte[] key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using (var stream = new FileStream(keyPath, options))
        {
            stream.Write(key);
        }
        return key;
    }
}