using System.IO;
#if !NET40
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
#endif

namespace Sputnik;

// Creates an RSA key pair: the private half stays in the app (encrypted by Windows),
// the public half is one line to add to ~/.ssh/authorized_keys on the server.
internal static class SshKeys
{
    internal static (string Private, string Public) Generate()
    {
#if NET40
        using var transport = new NativeTransport();
        var pair = transport.Call<string[]>(new { op = "generate" });
        return (pair[0], pair[1]);
#else
        var generator = new RsaKeyPairGenerator();
        generator.Init(new Org.BouncyCastle.Crypto.KeyGenerationParameters(new SecureRandom(), 3072));
        var pair = generator.GenerateKeyPair();
        using var text = new StringWriter();
        var writer = new PemWriter(text);
        writer.WriteObject(pair.Private);
        writer.Writer.Flush();
        var publicKey = (RsaKeyParameters)pair.Public;
        return (text.ToString(), PublicLine(publicKey.Exponent.ToByteArray(), publicKey.Modulus.ToByteArray()));
#endif
    }

    internal static string PublicLine(byte[] exponent, byte[] modulus)
    {
        using var buffer = new MemoryStream();
        void Part(byte[] data)
        {
            buffer.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length }, 0, 4);
            buffer.Write(data, 0, data.Length);
        }
        Part(System.Text.Encoding.ASCII.GetBytes("ssh-rsa"));
        Part(exponent);
        Part(modulus);
        return "ssh-rsa " + Convert.ToBase64String(buffer.ToArray()) + " sputnik";
    }

    // The one command to run on the server to allow this key.
    internal static string InstallCommand(string publicKey) =>
        "mkdir -p ~/.ssh && chmod 700 ~/.ssh && echo '" + publicKey + "' >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys";

    // Rejects anything that is not a readable private key.
    internal static void Validate(string pem)
    {
#if NET40
        using var transport = new NativeTransport();
        transport.Call<bool>(new { op = "validate", key = pem });
#else
        try { using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(pem)); _ = new Renci.SshNet.PrivateKeyFile(stream); }
        catch (Exception) { throw new InvalidOperationException("Это не закрытый SSH-ключ или он защищён парольной фразой."); }
#endif
    }
}
