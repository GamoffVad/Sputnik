using System.Diagnostics;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace Sputnik;

// One private child per operation/session. Requests travel exclusively over
// inherited pipes. No passwords, tokens or private keys in argv or temp files.
internal sealed class NativeTransport : IDisposable
{
    private readonly Process process;
    private readonly Stream input;
    private readonly BinaryReader output;

    internal NativeTransport()
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        process = Process.Start(new ProcessStartInfo(Path.Combine(folder, "Sputnik.Transport.exe"))
        {
            WorkingDirectory = folder,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new IOException("Не удалось запустить модуль совместимости.");
        input = process.StandardInput.BaseStream;
        output = new BinaryReader(new BufferedStream(process.StandardOutput.BaseStream, 32768));
    }

    private sealed class Reply<T>
    {
        public string? Error { get; set; }
        public T? Result { get; set; }
    }

    // The UTF-8 header is length-prefixed. For upload requests, the exact
    // binary length is part of the header so the helper can stream the data.
    internal T Call<T>(object command, Stream? upload = null)
    {
        byte[] header = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(command));
        if (header.Length > 1024 * 1024) throw new InvalidDataException("Слишком большой запрос.");
        input.Write(BitConverter.GetBytes(header.Length), 0, 4);
        input.Write(header, 0, header.Length);
        upload?.CopyTo(input);
        input.Flush();
        int length = output.ReadInt32();
        if (length is < 1 or > 16 * 1024 * 1024) throw new InvalidDataException("Неверный размер ответа.");
        byte[] bytes = output.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        var reply = JsonConvert.DeserializeObject<Reply<T>>(Encoding.UTF8.GetString(bytes),
            new JsonSerializerSettings { DateParseHandling = DateParseHandling.None, MetadataPropertyHandling = MetadataPropertyHandling.Ignore })
            ?? throw new InvalidDataException("Пустой ответ модуля совместимости.");
        if (!string.IsNullOrEmpty(reply.Error)) throw new InvalidOperationException(reply.Error);
        return reply.Result!;
    }

    // The terminating zero is only sent after successful transfer, including
    // checksum verification by archive/zip. A broken pipe must fail the import.
    internal Stream Body(long limit) => new BodyStream(output, limit);

    private sealed class BodyStream(BinaryReader reader, long limit) : Stream
    {
        private int remaining;
        private bool complete;
        private long received;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (complete || count == 0) return 0;
            if (remaining == 0)
            {
                remaining = reader.ReadInt32();
                if (remaining == 0) { complete = true; return 0; }
                if (remaining < 0 || remaining > 65536 || remaining > limit - received)
                    throw new InvalidDataException("Неверный размер блока данных.");
            }
            int n = reader.Read(buffer, offset, Math.Min(remaining, count));
            if (n == 0) throw new EndOfStreamException();
            received += n;
            remaining -= n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => received; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    internal void Cancel()
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose()
    {
        try
        {
            input.Dispose();
            output.Dispose();
            if (!process.WaitForExit(1000)) Cancel();
        }
        finally { process.Dispose(); }
    }
}
