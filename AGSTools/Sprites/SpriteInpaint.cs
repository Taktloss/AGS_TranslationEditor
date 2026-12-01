using System;

namespace AGSTools
{
    /// <summary>
    /// Removes what is inside a rectangle (usually painted-in words) by filling it from the pixels around it:
    /// every pixel is a mix of the four edges, weighted by how close each edge is. Plain colors stay plain and
    /// gradients carry on; fine patterns become a soft blur.
    /// </summary>
    public static class SpriteInpaint
    {
        /// <summary>How many pixels outside the rectangle are averaged for each edge sample, against noise.</summary>
        private const int Band = 2;

        /// <summary>Fills <paramref name="area"/> of <paramref name="image"/>; false if no side of it has pixels around.</summary>
        public static bool Fill(SpriteImage image, PixelArea area)
        {
            int x0 = Math.Max(0, area.X), y0 = Math.Max(0, area.Y);
            int x1 = Math.Min(image.Width, area.X + area.Width), y1 = Math.Min(image.Height, area.Y + area.Height);
            if (x0 >= x1 || y0 >= y1)
                return false;
            bool hasLeft = x0 > 0, hasRight = x1 < image.Width, hasTop = y0 > 0, hasBottom = y1 < image.Height;
            if (!hasLeft && !hasRight && !hasTop && !hasBottom)
                return false;

            // Edge samples are taken from the unchanged image
            var left = new Premultiplied[y1 - y0];
            var right = new Premultiplied[y1 - y0];
            for (int y = y0; y < y1; y++)
            {
                if (hasLeft)
                    left[y - y0] = Average(image, x0 - 1, y, -1, 0, x0);
                if (hasRight)
                    right[y - y0] = Average(image, x1, y, 1, 0, image.Width - x1);
            }
            var top = new Premultiplied[x1 - x0];
            var bottom = new Premultiplied[x1 - x0];
            for (int x = x0; x < x1; x++)
            {
                if (hasTop)
                    top[x - x0] = Average(image, x, y0 - 1, 0, -1, y0);
                if (hasBottom)
                    bottom[x - x0] = Average(image, x, y1, 0, 1, image.Height - y1);
            }

            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    var sum = new Premultiplied();
                    double weights = 0;
                    void Add(bool has, Premultiplied sample, int distance)
                    {
                        if (!has)
                            return;
                        double w = 1.0 / distance;
                        sum = sum.Plus(sample, w);
                        weights += w;
                    }
                    Add(hasLeft, left[y - y0], x - x0 + 1);
                    Add(hasRight, right[y - y0], x1 - x);
                    Add(hasTop, top[x - x0], y - y0 + 1);
                    Add(hasBottom, bottom[x - x0], y1 - y);
                    image[x, y] = sum.Scaled(1 / weights).ToArgb();
                }
            }
            return true;
        }

        /// <summary>Average of up to <see cref="Band"/> pixels going outward from (x, y).</summary>
        private static Premultiplied Average(SpriteImage image, int x, int y, int dx, int dy, int available)
        {
            var sum = new Premultiplied();
            int n = Math.Min(Band, available);
            for (int i = 0; i < n; i++)
                sum = sum.Plus(Premultiplied.From(image[x + dx * i, y + dy * i]), 1);
            return sum.Scaled(1.0 / n);
        }

        /// <summary>A color with its channels multiplied by alpha, so transparent pixels do not tint the mix.</summary>
        private readonly record struct Premultiplied(double A, double R, double G, double B)
        {
            public static Premultiplied From(uint argb)
            {
                double a = (argb >> 24) / 255.0;
                return new(a, ((argb >> 16) & 0xFF) * a, ((argb >> 8) & 0xFF) * a, (argb & 0xFF) * a);
            }

            public Premultiplied Plus(Premultiplied o, double w) => new(A + o.A * w, R + o.R * w, G + o.G * w, B + o.B * w);
            public Premultiplied Scaled(double f) => new(A * f, R * f, G * f, B * f);

            public uint ToArgb()
            {
                if (A <= 0.002)
                    return 0;
                static uint C(double v) => (uint)Math.Clamp(Math.Round(v), 0, 255);
                return C(A * 255) << 24 | C(R / A) << 16 | C(G / A) << 8 | C(B / A);
            }
        }
    }
}
