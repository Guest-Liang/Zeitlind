#:property PublishAot=false

using System.IO.Compression;

var outputDirectory = Directory.CreateDirectory(args[0]);
foreach (var sourcePath in args.Skip(1))
{
    using var input = File.OpenRead(sourcePath);
    using var compressed = new MemoryStream();
    using (var encoder = new BrotliStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
    {
        input.CopyTo(encoder);
    }

    var outputPath = Path.Combine(outputDirectory.FullName, Path.GetFileName(sourcePath) + ".br");
    File.WriteAllBytes(outputPath, compressed.ToArray());
}
