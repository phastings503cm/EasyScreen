namespace EasyScreen.Core.Tests;

public class ImageOpsTests
{
    private static PixelBuffer Noise(int w, int h)
    {
        var buffer = new PixelBuffer(w, h);
        uint seed = 12345;
        for (int i = 0; i < w * h; i++)
        {
            seed = seed * 1664525 + 1013904223;
            buffer.Data[i * 4] = (byte)(seed >> 24);
            buffer.Data[i * 4 + 1] = (byte)(seed >> 16);
            buffer.Data[i * 4 + 2] = (byte)(seed >> 8);
            buffer.Data[i * 4 + 3] = 255;
        }
        return buffer;
    }

    [Fact]
    public void PixelateMakesUniformBlocks()
    {
        var source = Noise(40, 30);
        var result = ImageOps.Pixelate(source, 10);
        for (int ty = 0; ty < 30; ty += 10)
            for (int tx = 0; tx < 40; tx += 10)
            {
                var first = result.Get(tx, ty);
                for (int y = ty; y < ty + 10; y++)
                    for (int x = tx; x < tx + 10; x++)
                        Assert.Equal(first, result.Get(x, y));
            }
        Assert.NotEqual(source.Get(0, 0), result.Get(0, 0));
    }

    [Fact]
    public void BlurSmoothsNoiseButKeepsAFlatColourFlat()
    {
        var noise = Noise(50, 50);
        var blurred = ImageOps.Blur(noise, 4);
        static double Variance(PixelBuffer b)
        {
            var values = Enumerable.Range(0, b.Width * b.Height).Select(i => (double)b.Data[i * 4 + 2]).ToArray();
            double mean = values.Average();
            return values.Select(v => (v - mean) * (v - mean)).Average();
        }
        Assert.True(Variance(blurred) < Variance(noise) / 10);

        var flat = PixelBuffer.Solid(20, 20, Rgba.Blue);
        var flatBlurred = ImageOps.Blur(flat, 6);
        Assert.Equal(Rgba.Blue, flatBlurred.Get(0, 0));
        Assert.Equal(Rgba.Blue, flatBlurred.Get(19, 19));
        Assert.All(ImageOps.BoxesForGauss(4), size => Assert.True(size % 2 == 1));
    }

    [Fact]
    public void MultiplyKeepsDarkTextDarkAndTintsLightAreas()
    {
        var image = new PixelBuffer(20, 2);
        image.Fill(0, 0, 10, 2, Rgba.White);
        image.Fill(10, 0, 10, 2, Rgba.Black);
        var coverage = Enumerable.Repeat((byte)255, 20 * 2).ToArray();
        ImageOps.MultiplyBlend(image, 0, 0, coverage, 20, 2, Rgba.Yellow);
        var tinted = image.Get(5, 0);
        Assert.True(tinted.R > 200);
        Assert.True(tinted.B < 80, "blue pulled down → yellow tint");
        Assert.Equal(Rgba.Black, image.Get(15, 0));
    }

    [Fact]
    public void ColorSamplerFindsBackgroundAndTextColours()
    {
        var image = PixelBuffer.Solid(60, 30, new Rgba(240, 240, 240));
        image.Fill(20, 10, 4, 10, new Rgba(20, 30, 200)); // "ink"
        image.Fill(30, 10, 4, 10, new Rgba(20, 30, 200));
        var result = ColorSampler.Sample(image, 1, new RectD(15, 8, 25, 14));
        Assert.Equal(new Rgba(240, 240, 240), result.Background);
        Assert.Equal(new Rgba(20, 30, 200), result.Text);
        Assert.InRange(result.InkRatio, 0.1, 0.5);
    }

    [Fact]
    public void TextEditCoversTheOriginalAndStartsWithTheSameText()
    {
        var image = PixelBuffer.Solid(200, 60, Rgba.White);
        image.Fill(20, 20, 60, 16, Rgba.Black);
        var rect = new RectD(20, 20, 60, 16);
        var edit = TextEditFactory.MakeTextEdit("Hello", rect, image, 1);
        var box = edit.TextBox!;
        Assert.Equal("Hello", box.Text);
        Assert.Equal(rect, box.Replacing);
        Assert.Equal(Rgba.White, box.BackgroundColor);
        Assert.True(AnnotationGeometry.ReplacementCover(box)!.Value.Contains(new PointD(50, 28)));
    }
}
