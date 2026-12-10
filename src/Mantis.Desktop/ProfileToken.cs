using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Mantis.Core;

namespace Mantis.Desktop;

internal static class RatingRemote
{
    internal static RatingClient Client { get; } = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
    })
    {
        BaseAddress = RatingClient.ServiceAddress,
        Timeout = TimeSpan.FromSeconds(20),
    });
}

internal static class ProfileToken
{
    private static string TokenPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Mantis Windows Native", "classifica.dpapi");

    internal static string? Get()
    {
        if (!File.Exists(TokenPath))
            return null;
        byte[] cipher = File.ReadAllBytes(TokenPath);
        byte[] clear = ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal static string Save(string token)
    {
        token = token.Trim();
        if (token.Length is 0 or > 512 || token.Any(char.IsWhiteSpace))
            throw new InvalidDataException("Inserisci un token valido.");
        string path = TokenPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] clear = Encoding.UTF8.GetBytes(token);
        try
        {
            byte[] cipher = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temporary, cipher);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            File.Delete(temporary);
        }
        return token;
    }
}
