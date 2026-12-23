using SGProjection.Core.State;
using SGProjection.Spike;

namespace SGProjection;

internal static class PreviewImageProcessor
{
    public static CaptureFramePixels Process(CaptureFramePixels source, EffectParams effects, int maximumWidth)
    {
        if (!effects.Enabled && source.Width <= maximumWidth)
        {
            return source;
        }

        var width = Math.Min(source.Width, maximumWidth);
        var height = Math.Max(1, (int)Math.Round(source.Height * (double)width / source.Width));
        var pixels = new byte[checked(width * height * 4)];
        Parallel.For(0, height, y =>
        {
            var sourceY = Math.Min(source.Height - 1, (int)(y * (double)source.Height / height));
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Min(source.Width - 1, (int)(x * (double)source.Width / width));
                var sourceIndex = (sourceY * source.Width + sourceX) * 4;
                var targetIndex = (y * width + x) * 4;
                pixels[targetIndex] = source.Pixels[sourceIndex];
                pixels[targetIndex + 1] = source.Pixels[sourceIndex + 1];
                pixels[targetIndex + 2] = source.Pixels[sourceIndex + 2];
                pixels[targetIndex + 3] = source.Pixels[sourceIndex + 3];
            }
        });

        if (!effects.Enabled)
        {
            return source.Width <= maximumWidth
                ? source
                : new CaptureFramePixels(width, height, pixels);
        }

        var radius = Math.Clamp((int)Math.Round(effects.ExpansionRadius), 0, 8);
        if (radius > 0)
        {
            pixels = FilterMinimum(FilterMinimum(pixels, width, height, radius, horizontal: true), width, height, radius, horizontal: false);
        }

        if (effects.Sharpen > 0)
        {
            pixels = ApplySharpen(pixels, width, height, (float)Math.Clamp(effects.Sharpen, 0, 1));
        }

        ApplyContrastAndInvert(pixels, (float)Math.Clamp(effects.Contrast, 0.5, 2), effects.Invert);
        return new CaptureFramePixels(width, height, pixels);
    }

    private static byte[] FilterMinimum(byte[] input, int width, int height, int radius, bool horizontal)
    {
        var output = new byte[input.Length];
        var lineLength = horizontal ? width : height;
        var lineCount = horizontal ? height : width;
        var deque = new int[lineLength + 2 * radius];

        for (var line = 0; line < lineCount; line++)
        {
            for (var channel = 0; channel < 4; channel++)
            {
                var head = 0;
                var tail = 0;
                for (var t = -radius; t < lineLength + radius; t++)
                {
                    var samplePosition = Math.Clamp(t, 0, lineLength - 1);
                    var sampleIndex = GetIndex(line, samplePosition, channel, width, horizontal);
                    while (tail > head)
                    {
                        var previousPosition = Math.Clamp(deque[tail - 1], 0, lineLength - 1);
                        if (input[GetIndex(line, previousPosition, channel, width, horizontal)] < input[sampleIndex])
                        {
                            break;
                        }

                        tail--;
                    }

                    if (tail == deque.Length)
                    {
                        Array.Copy(deque, head, deque, 0, tail - head);
                        tail -= head;
                        head = 0;
                    }

                    deque[tail++] = t;
                    while (tail > head && deque[head] < t - 2 * radius)
                    {
                        head++;
                    }

                    if (t >= radius)
                    {
                        var outputPosition = t - radius;
                        var minimumPosition = Math.Clamp(deque[head], 0, lineLength - 1);
                        var outputIndex = GetIndex(line, outputPosition, channel, width, horizontal);
                        output[outputIndex] = input[GetIndex(line, minimumPosition, channel, width, horizontal)];
                    }
                }
            }
        }

        return output;
    }

    private static int GetIndex(int line, int position, int channel, int width, bool horizontal) =>
        horizontal ? (line * width + position) * 4 + channel : (position * width + line) * 4 + channel;

    private static byte[] ApplySharpen(byte[] input, int width, int height, float strength)
    {
        var output = (byte[])input.Clone();
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var index = (y * width + x) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var center = input[index + channel];
                    var neighbors = input[index - 4 + channel] + input[index + 4 + channel] +
                        input[index - width * 4 + channel] + input[index + width * 4 + channel];
                    var value = center + strength * (center - neighbors * 0.25f);
                    output[index + channel] = (byte)Math.Clamp((int)Math.Round(value), 0, 255);
                }
            }
        }

        return output;
    }

    private static void ApplyContrastAndInvert(byte[] pixels, float contrast, bool invert)
    {
        for (var index = 0; index < pixels.Length; index += 4)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var value = 128 + (pixels[index + channel] - 128) * contrast;
                var adjusted = Math.Clamp((int)Math.Round(value), 0, 255);
                pixels[index + channel] = (byte)(invert ? 255 - adjusted : adjusted);
            }
        }
    }
}
