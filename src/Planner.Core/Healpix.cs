namespace Planner.Core;

/// <summary>
/// The HEALPix nested scheme that HiPS tiles use (Gorski et al. 2005; HiPS 1.0, IVOA 2017): sky directions to pixel numbers and
/// back, and the tiles that touch a disc. A port of the loc2pix / pix2loc steps of healpix_base, with continuous face coordinates
/// kept so a tile can be sampled between its pixels. Equatorial (ICRS) directions only, as every survey of the Framing picker is.
/// </summary>
public static class Healpix
{
    private const double Degrees = Math.PI / 180.0;
    private const double HalfPi = Math.PI / 2;

    private static readonly int[] Jrll = { 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4 };
    private static readonly int[] Jpll = { 1, 3, 5, 7, 0, 2, 4, 6, 1, 3, 5, 7 };

    public const int MaxOrder = 29;

    public static long PixelCount(int order) => 12L << (2 * order);

    /// <summary>The side of a pixel at the order, as the square root of its area, in degrees.</summary>
    public static double PixelSizeDeg(int order) => Math.Sqrt(4 * Math.PI / PixelCount(order)) / Degrees;

    /// <summary>The bits of v in the even places (x of the nested index).</summary>
    public static long Spread(long v)
    {
        long r = 0;
        for (var b = 0; b < 31; b++)
            r |= ((v >> b) & 1) << (2 * b);
        return r;
    }

    /// <summary>The bits in the even places, packed together (the inverse of <see cref="Spread"/>).</summary>
    public static long Compress(long v)
    {
        long r = 0;
        for (var b = 0; b < 31; b++)
            r |= ((v >> (2 * b)) & 1) << b;
        return r;
    }

    public static long XyfToNest(int order, long ix, long iy, int face) => ((long)face << (2 * order)) + Spread(ix) + 2 * Spread(iy);

    public static (long Ix, long Iy, int Face) NestToXyf(int order, long pix)
    {
        var face = (int)(pix >> (2 * order));
        var inFace = pix & ((1L << (2 * order)) - 1);
        return (Compress(inFace), Compress(inFace >> 1), face);
    }

    /// <summary>
    /// The face and the continuous position on it at the order (0 to nside on each side; the pixel is the whole part), for a unit
    /// vector. The same steps as healpix_base's loc2pix, before the whole parts are taken.
    /// </summary>
    public static (double X, double Y, int Face) VectorToFace(int order, double x, double y, double z)
    {
        long nside = 1L << order;
        var za = Math.Abs(z);
        var phi = Math.Atan2(y, x);
        var tt = phi / HalfPi % 4.0;
        if (tt < 0)
            tt += 4.0;

        double fx, fy;
        int face;
        if (za <= 2.0 / 3.0)
        {
            double t1 = nside * (0.5 + tt), t2 = nside * (z * 0.75);
            double up = t1 - t2, down = t1 + t2;
            long jp = (long)Math.Floor(up), jm = (long)Math.Floor(down);
            long ifp = jp >> order, ifm = jm >> order;
            face = (int)(ifp == ifm ? (ifp | 4) : ifp < ifm ? ifp : ifm + 8);
            fx = down - (ifm << order);
            fy = nside - (up - (ifp << order));
        }
        else
        {
            var ntt = Math.Min(3, (int)tt);
            var tp = tt - ntt;
            // sqrt(3 (1 - za)) loses digits near the pole; 3 (1 - z^2) / (1 + za) is the same and keeps them.
            var tmp = nside * Math.Sqrt(3 * (x * x + y * y) / (1 + za));
            double jp = tp * tmp, jm = (1 - tp) * tmp;
            if (z >= 0)
            {
                face = ntt;
                fx = nside - jm;
                fy = nside - jp;
            }
            else
            {
                face = ntt + 8;
                fx = jp;
                fy = jm;
            }
        }

        var top = nside - 1e-9;
        return (Math.Clamp(fx, 0, top), Math.Clamp(fy, 0, top), face);
    }

    public static (double X, double Y, double Z) Vector(double raDeg, double decDeg)
    {
        double a = raDeg * Degrees, d = decDeg * Degrees;
        return (Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d));
    }

    public static long AngToNest(int order, double raDeg, double decDeg)
    {
        var (x, y, z) = Vector(raDeg, decDeg);
        return VectorToNest(order, x, y, z);
    }

    public static long VectorToNest(int order, double x, double y, double z)
    {
        var (fx, fy, face) = VectorToFace(order, x, y, z);
        return XyfToNest(order, (long)fx, (long)fy, face);
    }

    /// <summary>The centre of a nested pixel: right ascension 0 to 360 and declination, in degrees (healpix_base's pix2loc).</summary>
    public static (double RaDeg, double DecDeg) NestToAng(int order, long pix)
    {
        long nside = 1L << order;
        var (ix, iy, face) = NestToXyf(order, pix);
        double fact2 = 4.0 / PixelCount(order), fact1 = (nside << 1) * fact2;
        var jr = ((long)Jrll[face] << order) - ix - iy - 1;
        long nr;
        double z;
        if (jr < nside)
        {
            nr = jr;
            z = 1 - nr * nr * fact2;
        }
        else if (jr > 3 * nside)
        {
            nr = nside * 4 - jr;
            z = nr * nr * fact2 - 1;
        }
        else
        {
            nr = nside;
            z = (2 * nside - jr) * fact1;
        }

        var tmp = Jpll[face] * nr + ix - iy;
        if (tmp < 0)
            tmp += 8 * nr;
        var phi = nr == nside ? 0.75 * HalfPi * tmp * fact1 : 0.5 * HalfPi * tmp / nr;
        var ra = phi / Degrees % 360.0;
        return (ra < 0 ? ra + 360 : ra, Math.Asin(Math.Clamp(z, -1, 1)) / Degrees);
    }

    /// <summary>The angle between two directions, in degrees.</summary>
    public static double SeparationDeg(double ra1, double dec1, double ra2, double dec2)
    {
        var (x1, y1, z1) = Vector(ra1, dec1);
        var (x2, y2, z2) = Vector(ra2, dec2);
        return Math.Acos(Math.Clamp(x1 * x2 + y1 * y2 + z1 * z2, -1, 1)) / Degrees;
    }

    /// <summary>
    /// The pixels at the order that touch a disc (a few more at its edge, never fewer), in ascending order. Walks down from the twelve
    /// base pixels. A pixel's corners are within about 0.85 of its size from its centre, so a pixel is kept while its centre is within
    /// the radius plus its size, and a coarser one, whose children reach a little further, while within the radius plus twice its size.
    /// </summary>
    public static IReadOnlyList<long> DiscPixels(int order, double raDeg, double decDeg, double radiusDeg)
    {
        var found = new List<long>();
        void Walk(int level, long pix)
        {
            var (ra, dec) = NestToAng(level, pix);
            if (SeparationDeg(ra, dec, raDeg, decDeg) > radiusDeg + (level == order ? 1 : 2) * PixelSizeDeg(level))
                return;
            if (level == order)
            {
                found.Add(pix);
                return;
            }

            for (var child = 0; child < 4; child++)
                Walk(level + 1, pix * 4 + child);
        }

        for (var basePixel = 0; basePixel < 12; basePixel++)
            Walk(0, basePixel);
        found.Sort();
        return found;
    }
}
