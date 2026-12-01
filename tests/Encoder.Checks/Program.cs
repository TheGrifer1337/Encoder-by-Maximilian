using System.Security.Cryptography;
using Encoder.Core;

string scratch = Path.Combine(Path.GetTempPath(), "encoder-check-" + Guid.NewGuid());
Directory.CreateDirectory(scratch);
try
{
    const string Password = "Zeder-glitzert-im-Schnee-65";
    string source = Path.Combine(scratch, "Geschützte Fotos");
    string vaultPath = Path.Combine(scratch, "vault");
    Directory.CreateDirectory(Path.Combine(source, "Leerer Ordner"));
    string secret = Path.Combine(source, "Urlaubsfoto.png");
    byte[] data = RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 19);
    File.WriteAllBytes(secret, data);
    File.WriteAllBytes(Path.Combine(source, "Leer.txt"), []);
    using (Vault vault = Vault.Create(vaultPath, Password))
    {
        vault.Add([source, secret]);
        Check(vault.Entries.Count == 5, "Ordnerimport, leere Datei und Mehrfachimport");
        Throws<IOException>(() => vault.Add([secret, Path.Combine(source, "fehlt.txt")]));
        Check(vault.Entries.Count == 5 && Directory.GetFiles(vaultPath).Length == 4, "Import-Rollback");
        Throws<IOException>(() => vault.Add([scratch]));
    }
    Throws<CryptographicException>(() => Vault.Open(vaultPath, "falsches Passwort"));
    string backup = Path.Combine(scratch, "sicherung.encvault");
    string restored = Path.Combine(scratch, "restored");
    using (Vault vault = Vault.Open(vaultPath, Password))
    {
        VaultEntry folder = vault.Entries.First(entry => entry.Path == "Geschützte Fotos");
        VaultEntry file = vault.Entries.First(entry => entry.Path == "Urlaubsfoto.png");
        using (Stream range = vault.OpenRead(file, 1024 * 1024 - 15, 70))
        {
            byte[] excerpt = new byte[70];
            range.ReadExactly(excerpt);
            Check(excerpt.AsSpan().SequenceEqual(data.AsSpan(1024 * 1024 - 15, 70)), "Verschlüsselte Bereichslesegrenze");
            range.Seek(-7, SeekOrigin.End);
            Check(range.ReadByte() == excerpt[^7], "Springen im verschlüsselten Stream");
        }
        byte[] cipher = File.ReadAllBytes(Path.Combine(vaultPath, file.Blob!.Value.ToString("N") + ".enc"));
        Check(!cipher.AsSpan(0, 100).SequenceEqual(data.AsSpan(0, 100)), "Verschlüsselte Dateiinhalte");
        byte[] catalog = File.ReadAllBytes(Path.Combine(vaultPath, "catalog.enc"));
        Check(!System.Text.Encoding.UTF8.GetString(catalog).Contains("Urlaubsfoto"), "Verschlüsselte Dateinamen");
        string exported = Path.Combine(scratch, "Export");
        vault.Export(folder, exported);
        Check(File.ReadAllBytes(Path.Combine(exported, "Urlaubsfoto.png")).SequenceEqual(data), "Ordnerexport");
        Check(Directory.Exists(Path.Combine(exported, "Leerer Ordner")), "Leere Ordner");
        Throws<IOException>(() => vault.Export(folder, exported));
        vault.Backup(backup);
        vault.Remove(folder);
        Check(vault.Entries.Count == 1, "Entfernen eines Ordners");
    }
    Throws<CryptographicException>(() => Vault.Restore(restored, backup, "falsches Passwort"));
    Check(!Directory.Exists(restored), "Wiederherstellung ohne Teilzustand");
    Vault.Restore(restored, backup, Password);
    using (Vault vault = Vault.Open(restored, Password))
    {
        Check(vault.Entries.Count == 5, "Vollständige Wiederherstellung");
        VaultEntry file = vault.Entries.First(entry => entry.Path == "Urlaubsfoto.png");
        string blob = Path.Combine(restored, file.Blob!.Value.ToString("N") + ".enc");
        byte[] cipher = File.ReadAllBytes(blob);
        cipher[^1] ^= 0x80;
        File.WriteAllBytes(blob, cipher);
        using (Stream range = vault.OpenRead(file, file.Length - 1, 1))
            Throws<CryptographicException>(() => range.ReadByte());
        string target = Path.Combine(scratch, "corrupt.png");
        Throws<CryptographicException>(() => vault.Export(file, target));
        Check(!File.Exists(target) && !Directory.EnumerateFiles(scratch, "*.part").Any(), "Manipulationsschutz");
    }
    using (Vault vault = Vault.Open(vaultPath, Password))
    {
        VaultEntry original = vault.Entries.Single(entry => entry.Path == "Urlaubsfoto.png");
        vault.Add([source]);
        VaultEntry folder = vault.Entries.Single(entry => entry.Path == "Geschützte Fotos");
        Throws<IOException>(() => vault.Relocate(folder, "Geschützte Fotos/Leerer Ordner", "Verschoben"));
        Throws<IOException>(() => vault.Relocate(original, folder.Path, "Urlaubsfoto.png"));
        Check(vault.Relocate(original, folder.Path, "Umbenannt.png") == "Geschützte Fotos/Umbenannt.png",
            "Datei umbenennen und verschieben");
        Check(vault.Relocate(folder, "", "Album") == "Album", "Ordner umbenennen");
        Check(vault.Entries.Any(entry => entry.Path == "Album/Leerer Ordner"), "Unterordner übernehmen den neuen Pfad");
    }
    using (Vault vault = Vault.Open(vaultPath, Password))
    {
        var file = vault.Entries.Single(entry => entry.Path == "Album/Umbenannt.png");
        using var contents = new MemoryStream();
        vault.ReadFile(file, contents);
        Check(contents.ToArray().SequenceEqual(data), "Verschobene Datei ist nach Neustart vollständig lesbar");
    }
    Console.WriteLine("Alle Tresorprüfungen erfolgreich.");
}
finally { Directory.Delete(scratch, true); }

static void Check(bool success, string scenario)
{
    if (!success) throw new Exception("Test fehlgeschlagen: " + scenario);
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception("Erwarteter Fehler fehlt: " + typeof(T).Name);
}
