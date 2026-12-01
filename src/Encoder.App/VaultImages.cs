using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Encoder.Core;

namespace Encoder.App;

internal static class VaultImages
{
    internal static bool Supports(VaultEntry entry) => entry.Blob is not null &&
        Path.GetExtension(entry.Path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff";

    internal static Bitmap Load(Vault vault, VaultEntry entry)
    {
        if (entry.Length > 30 * 1024 * 1024)
            throw new InvalidDataException("Dieses Bild ist zu groß für die Ansicht im Tresor.");

        using var buffer = new MemoryStream((int)entry.Length);
        try
        {
            vault.ReadFile(entry, buffer);
            buffer.Position = 0;
            using Image image = Image.FromStream(buffer, useEmbeddedColorManagement: false, validateImageData: true);
            if ((long)image.Width * image.Height > 40_000_000)
                throw new InvalidDataException("Dieses Bild hat zu viele Pixel für die Ansicht im Tresor.");
            return new Bitmap(image);
        }
        catch (Exception ex) when (IsReadError(ex) && ex is not InvalidDataException)
        {
            throw new InvalidDataException("Dieses Bild konnte im Tresor nicht geöffnet werden.", ex);
        }
        finally { CryptographicOperations.ZeroMemory(buffer.GetBuffer()); }
    }

    internal static bool IsReadError(Exception error) => error is InvalidDataException or IOException or
        CryptographicException or ArgumentException or ExternalException or OutOfMemoryException;
}
