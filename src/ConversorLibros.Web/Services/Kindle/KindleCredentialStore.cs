using System.Security.Cryptography;
using System.Text;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>Stores the SMTP password encrypted with DPAPI for the current Windows user.</summary>
public sealed class KindleCredentialStore(string? credentialPath = null)
{
    private readonly string _credentialPath = credentialPath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConversorLibros", "kindle.credential");

    public bool HasPassword => File.Exists(_credentialPath);

    public void Save(string password)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }

        var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser);

        Directory.CreateDirectory(Path.GetDirectoryName(_credentialPath)!);
        var tempPath = _credentialPath + ".tmp";
        File.WriteAllBytes(tempPath, encrypted);
        File.Move(tempPath, _credentialPath, overwrite: true);
    }

    /// <exception cref="KindleMailException">The credential is missing or this user cannot decrypt it.</exception>
    public string Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }

        try
        {
            return Encoding.UTF8.GetString(
                ProtectedData.Unprotect(File.ReadAllBytes(_credentialPath), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new KindleMailException(
                KindleMailFailure.Credentials,
                "No se pudo leer la contraseña guardada. Vuelve a escribirla en Ajustes.",
                ex);
        }
    }
}
