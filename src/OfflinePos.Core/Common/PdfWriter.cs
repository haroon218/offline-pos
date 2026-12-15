using System.IO.Compression;
using System.Text;

namespace OfflinePos.Core.Common;

/// <summary>One PDF page: a picture of the page (24-bit RGB, top row first) and its paper size in millimetres.</summary>
public sealed record PdfPage(int PixelWidth, int PixelHeight, byte[] Rgb, double WidthMm, double HeightMm);

/// <summary>
/// Writes a PDF in which every page is one lossless picture. Small and dependency-free; opens in every
/// PDF reader and on phones (WhatsApp), and prints exactly like the paper copy.
/// </summary>
public static class PdfWriter
{
    private const double MmToPt = 72.0 / 25.4;

    public static void Save(string path, IReadOnlyList<PdfPage> pages, string title)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        using (var fs = File.Create(temp)) Write(fs, pages, title);
        File.Move(temp, path, overwrite: true);
    }

    public static void Write(Stream output, IReadOnlyList<PdfPage> pages, string title)
    {
        if (pages.Count == 0) throw new BusinessException("Nothing to save.");
        foreach (var p in pages)
        {
            if (p.PixelWidth <= 0 || p.PixelHeight <= 0 || p.Rgb.Length != p.PixelWidth * p.PixelHeight * 3)
                throw new ArgumentException("Page picture size does not match its pixels.");
        }

        var offsets = new List<long>();
        var pos = new CountingStream(output);
        void Raw(string s) { var b = Encoding.ASCII.GetBytes(s); pos.Write(b, 0, b.Length); }
        void Begin(int id) { while (offsets.Count < id) offsets.Add(0); offsets[id - 1] = pos.Position; Raw($"{id} 0 obj\n"); }

        Raw("%PDF-1.4\n");
        pos.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);               // binary marker line

        // Object ids: 1 catalog, 2 pages, 3 info, then 3 per page (page, content, image).
        int PageId(int i) => 4 + i * 3;
        Begin(1); Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        Raw("<< /Type /Pages /Count " + pages.Count + " /Kids [" + string.Join(" ", pages.Select((_, i) => $"{PageId(i)} 0 R")) + "] >>\nendobj\n");
        Begin(3);
        Raw($"<< /Title {PdfString(title)} /Producer (CH Aslam Autos POS) /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>\nendobj\n");

        for (int i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            double w = Math.Round(p.WidthMm * MmToPt, 2), h = Math.Round(p.HeightMm * MmToPt, 2);
            int pageId = PageId(i), contentId = pageId + 1, imageId = pageId + 2;
            string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

            Begin(pageId);
            Raw($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(w)} {F(h)}] /Resources << /XObject << /Im0 {imageId} 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");

            var content = Encoding.ASCII.GetBytes($"q {F(w)} 0 0 {F(h)} 0 0 cm /Im0 Do Q\n");
            Begin(contentId);
            Raw($"<< /Length {content.Length} >>\nstream\n");
            pos.Write(content, 0, content.Length);
            Raw("\nendstream\nendobj\n");

            var packed = Deflate(p.Rgb);
            Begin(imageId);
            Raw($"<< /Type /XObject /Subtype /Image /Width {p.PixelWidth} /Height {p.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {packed.Length} >>\nstream\n");
            pos.Write(packed, 0, packed.Length);
            Raw("\nendstream\nendobj\n");
        }

        var xref = pos.Position;
        Raw($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Raw($"{o:0000000000} 00000 n \n");
        Raw($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        pos.Flush();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
        return ms.ToArray();
    }

    /// <summary>PDF text string: plain ASCII in brackets, anything else as UTF-16 hex.</summary>
    private static string PdfString(string s)
    {
        if (s.All(c => c >= 32 && c < 127))
            return "(" + s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";
        var sb = new StringBuilder("<FEFF");
        foreach (var c in s) sb.Append(((int)c).ToString("X4"));
        return sb.Append('>').ToString();
    }

    private sealed class CountingStream : Stream
    {
        private readonly Stream _inner;
        private long _pos;
        public CountingStream(Stream inner) => _inner = inner;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _pos;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { _inner.Write(buffer, offset, count); _pos += count; }
    }
}
