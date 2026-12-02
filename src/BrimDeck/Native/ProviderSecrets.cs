using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck.Native;

public sealed class ProviderSecrets(string directory) : IProviderSecrets
{
    private readonly object _gate = new();
    private string FilePath => Path.Combine(directory, "secrets.dat");
    private Dictionary<Guid, string> Load() => File.Exists(FilePath)
        ? JsonSerializer.Deserialize<Dictionary<Guid, string>>(File.ReadAllBytes(FilePath)) ?? [] : [];
    public string Read(Guid instanceId)
    {
        lock (_gate)
        {
            if (!Load().TryGetValue(instanceId, out var encrypted)) return "";
            var plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }
    public void Write(Guid instanceId, string secret)
    {
        lock (_gate)
        {
            var values = LoadForWrite();
            if (secret.Length == 0) values.Remove(instanceId);
            else
            {
                var plain = Encoding.UTF8.GetBytes(secret);
                try { values[instanceId] = Convert.ToBase64String(ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
            Directory.CreateDirectory(directory);
            var temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(values)); File.Move(temp, FilePath, true);
        }
    }
    public void Delete(Guid instanceId) => Write(instanceId, "");
    // A file that no longer reads as the store's JSON (cut short, written over by another program) would refuse every change
    // and leave the user no way to save a key again. Its keys cannot be read either way, so a copy is kept beside the store
    // and the change starts from an empty store.
    private Dictionary<Guid, string> LoadForWrite()
    {
        try { return Load(); }
        catch (JsonException) { KeepBroken(); return []; }
    }
    // Each unreadable file gets a name of its own ("secrets.broken-20261202-213000.dat", then "-2", "-3" within the same
    // second), so a file that breaks again never writes over the one kept before it, as AgendaStore keeps its own.
    private void KeepBroken()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var kept = Path.Combine(directory, $"secrets.broken-{stamp}.dat");
        for (int i = 2; File.Exists(kept); i++) kept = Path.Combine(directory, $"secrets.broken-{stamp}-{i}.dat");
        File.Copy(FilePath, kept);
    }
}
