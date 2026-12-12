using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Mantis.Core;

namespace Mantis.Desktop;

internal static class RatingRemote
{
#if MANTIS_RATING_TEST
    internal static Uri Address { get; } = new("http://127.0.0.1:8787/");
    internal const string ProfileName = "Mantis Windows Native - Collaudo";
#else
    internal static Uri Address { get; } = RatingClient.ServiceAddress;
    internal const string ProfileName = "Mantis Windows Native";
#endif
    internal static RatingClient Client { get; } = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
    })
    {
        BaseAddress = Address,
        Timeout = TimeSpan.FromSeconds(20),
    });
}

internal static class ProfileToken
{
    private static string TokenPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        RatingRemote.ProfileName, "classifica.dpapi");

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
