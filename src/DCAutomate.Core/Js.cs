using System;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace DCAutomate.Core
{
    /// <summary>
    /// JavaScript's numbers, for the one part of DCAutomate that ran in a
    /// browser: the PRoW page, whose exports (Lib/ProwDxf.cs) have to stay the
    /// files that page saved, byte for byte. Everything else follows Python
    /// through <see cref="Py"/>; do not use this class for code that came from
    /// pyMEP.
    ///
    /// Nothing here leans on how the runtime writes or reads a double - .NET
    /// Framework 4.8 (Revit 2022-2024) and .NET 8 differ there - nor on its
    /// Math.Atan2, Math.Round or Math.Max: text comes from the double's own
    /// bits by whole-number arithmetic, and the functions give what the
    /// browser's engine gives (Chromium: a length summed as V8 sums it, an
    /// angle as the double nearest to it - <see cref="Atan2"/> says where
    /// the browser's own is not quite that). Only +, -, *, /, square root,
    /// floor and ceiling are taken from the machine, and those are the same
    /// everywhere. tests/DCAutomate.Tests/ProwDxfTests.cs holds every member
    /// to what Chromium answers for lists of numbers
    /// (tools/prow/dxf_golden.js).
    /// </summary>
    public static class Js
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // =================================================================
        // number to text
        // =================================================================

        /// <summary>
        /// Number.prototype.toFixed: <paramref name="digits"/> decimals, the
        /// last one rounded on the double's exact value, a tie upwards
        /// ((0.5).toFixed(0) is "1", (1.005).toFixed(2) is "1.00",
        /// (-0.00001).toFixed(4) is "-0.0000"). From 1e21 on, and for NaN and
        /// the infinities, what <see cref="Str"/> gives.
        /// </summary>
        public static string ToFixed(double x, int digits)
        {
            if (digits < 0 || digits > 100) throw new ArgumentOutOfRangeException("digits", "toFixed() digits argument must be between 0 and 100");
            if (double.IsNaN(x)) return "NaN";
            if (double.IsInfinity(x)) return x > 0 ? "Infinity" : "-Infinity";
            double a = Math.Abs(x);
            if (a >= 1e21) return Str(x);
            long m; int e;
            Split(a, out m, out e);
            string n = digits <= 9 && a < 1e9
                ? Scaled((ulong)m, -e, Pow10U[digits]).ToString(Inv)
                : ScaledBig(m, e, digits).ToString(Inv);
            var sb = new StringBuilder(n.Length + digits + 3);
            if (x < 0) sb.Append('-');                      // not for -0
            if (digits == 0) return sb.Append(n).ToString();
            if (n.Length <= digits) sb.Append("0.").Append('0', digits - n.Length).Append(n);
            else sb.Append(n, 0, n.Length - digits).Append('.').Append(n, n.Length - digits, digits);
            return sb.ToString();
        }

        /// <summary>
        /// String(number): the shortest decimal that reads back as the same
        /// double ("0.1", "113.32", "1e+21", "1e-7"), laid out as JavaScript
        /// does; -0 is "0".
        /// </summary>
        public static string Str(double x)
        {
            if (double.IsNaN(x)) return "NaN";
            if (x == 0) return "0";
            if (double.IsInfinity(x)) return x > 0 ? "Infinity" : "-Infinity";
            if (x < 0) return "-" + Str(-x);
            if (x < 9007199254740992.0 && x == Math.Floor(x)) return ((long)x).ToString(Inv);
            string digits; int n;
            Shortest(x, out digits, out n);                 // x = 0.DIGITS x 10^n
            int k = digits.Length;
            var sb = new StringBuilder(k + 8);
            if (k <= n && n <= 21) sb.Append(digits).Append('0', n - k);
            else if (0 < n && n <= 21) sb.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
            else if (-6 < n && n <= 0) sb.Append("0.").Append('0', -n).Append(digits);
            else
            {
                sb.Append(digits[0]);
                if (k > 1) sb.Append('.').Append(digits, 1, k - 1);
                sb.Append('e').Append(n - 1 < 0 ? '-' : '+').Append(Math.Abs(n - 1).ToString(Inv));
            }
            return sb.ToString();
        }

        /// <summary>|x| = m x 2^e with m a whole number below 2^53.</summary>
        private static void Split(double a, out long m, out int e)
        {
            long bits = BitConverter.DoubleToInt64Bits(a) & 0x7FFFFFFFFFFFFFFFL;
            int be = (int)(bits >> 52);
            long frac = bits & 0xFFFFFFFFFFFFFL;
            if (be == 0) { m = frac; e = -1074; }
            else { m = frac | (1L << 52); e = be - 1075; }
        }

        private static readonly ulong[] Pow10U = { 1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000 };

        /// <summary>floor(m x p / 2^s + 1/2) for m below 2^53, p below 2^32 and a result below 2^63: the product in 128 bits.</summary>
        private static ulong Scaled(ulong m, int s, ulong p)
        {
            if (s > 127) return 0;                          // the product is below 2^85
            ulong lo = (m & 0xFFFFFFFFUL) * p;
            ulong mid = (m >> 32) * p;
            ulong hi = mid >> 32, add = mid << 32;
            lo += add; if (lo < add) hi++;
            if (s <= 64) { ulong half = 1UL << (s - 1); lo += half; if (lo < half) hi++; }
            else hi += 1UL << (s - 65);
            if (s < 64) return (hi << (64 - s)) | (lo >> s);
            return s == 64 ? hi : hi >> (s - 64);
        }

        /// <summary>The same for any size: floor(m x 2^e x 10^digits + 1/2).</summary>
        private static BigInteger ScaledBig(long m, int e, int digits)
        {
            BigInteger num = (BigInteger)m * BigInteger.Pow(10, digits);
            if (e >= 0) return num << e;
            BigInteger den = BigInteger.One << -e;
            return (num * 2 + den) / (den * 2);
        }

        /// <summary>
        /// The shortest digits that read back as x (x above 0), and of those
        /// the nearest to x, a tie to the even digit; x = 0.DIGITS x 10^n.
        /// Steele and White's and Burger and Dybvig's free-format algorithm
        /// in whole numbers.
        /// </summary>
        private static void Shortest(double x, out string digits, out int n)
        {
            long m; int e;
            Split(x, out m, out e);
            bool even = (m & 1) == 0;                       // a reader that rounds to even takes the ends of the gap too
            bool narrowBelow = m == (1L << 52) && e > -1074;     // a power of two: the doubles below lie half as far apart
            BigInteger r, s, up, down;                      // x = r / s; half the gap above and below: up / s, down / s
            if (e >= 0)
            {
                BigInteger b = BigInteger.One << e;
                if (!narrowBelow) { r = m * b * 2; s = 2; up = b; down = b; }
                else { r = m * b * 4; s = 4; up = b * 2; down = b; }
            }
            else
            {
                BigInteger b = BigInteger.One << -e;
                if (!narrowBelow) { r = (BigInteger)m * 2; s = b * 2; up = 1; down = 1; }
                else { r = (BigInteger)m * 4; s = b * 4; up = 2; down = 1; }
            }
            int bitsOfM = 0;
            for (long t = m; t != 0; t >>= 1) bitsOfM++;
            int k = (int)Math.Ceiling((e + bitsOfM) * 0.30102999566398120);      // about log10(x); put right below
            if (k >= 0) s *= BigInteger.Pow(10, k);
            else { BigInteger f = BigInteger.Pow(10, -k); r *= f; up *= f; down *= f; }
            while (even ? r + up >= s : r + up > s) { s *= 10; k++; }
            while (even ? (r + up) * 10 < s : (r + up) * 10 <= s) { r *= 10; up *= 10; down *= 10; k--; }
            var sb = new StringBuilder(17);
            for (;;)
            {
                r *= 10; up *= 10; down *= 10;
                BigInteger rem;
                int d = (int)BigInteger.DivRem(r, s, out rem);
                r = rem;
                bool low = even ? r <= down : r < down;
                bool high = even ? r + up >= s : r + up > s;
                if (!low && !high) { sb.Append((char)('0' + d)); continue; }
                if (low && high)
                {
                    int c = (r * 2).CompareTo(s);
                    if (c > 0 || (c == 0 && (d & 1) == 1)) d++;
                }
                else if (high) d++;
                sb.Append((char)('0' + d));
                break;
            }
            digits = sb.ToString();
            n = k;
        }

        // =================================================================
        // text to number
        // =================================================================

        private static readonly double[] Pow10 = MakePow10();

        private static double[] MakePow10()
        {
            var p = new double[23];                         // 10^0 .. 10^22: each one a double exactly
            p[0] = 1.0;
            for (int i = 1; i < p.Length; i++) p[i] = p[i - 1] * 10.0;
            return p;
        }

        /// <summary>
        /// Number(text): the double nearest to a decimal numeral ("12",
        /// "-0.5", ".5", "5.", "1e3", "Infinity", "0x1F"), a tie to the even
        /// one, whatever its length; white space around it is ignored, ""
        /// is 0 and anything else NaN.
        /// </summary>
        public static double Number(string text)
        {
            if (text == null) return double.NaN;
            string t = Trim(text);
            if (t.Length == 0) return 0.0;
            if (t.Length > 2 && t[0] == '0')
            {
                int radix = t[1] == 'x' || t[1] == 'X' ? 16 : t[1] == 'o' || t[1] == 'O' ? 8 : t[1] == 'b' || t[1] == 'B' ? 2 : 0;
                if (radix != 0)
                {
                    BigInteger v = BigInteger.Zero;
                    for (int j = 2; j < t.Length; j++)
                    {
                        int d = HexDigit(t[j]);
                        if (d < 0 || d >= radix) return double.NaN;
                        v = v * radix + d;
                    }
                    return Nearest(v, BigInteger.One);
                }
            }
            int i = 0;
            bool neg = false;
            if (t[0] == '+' || t[0] == '-') { neg = t[0] == '-'; i = 1; }
            if (t.Length - i == 8 && string.CompareOrdinal(t, i, "Infinity", 0, 8) == 0)
                return neg ? double.NegativeInfinity : double.PositiveInfinity;
            int end;
            double a = Decimal(t, i, t.Length, out end);
            if (end != t.Length || double.IsNaN(a)) return double.NaN;
            return neg ? -a : a;
        }

        /// <summary>
        /// The unsigned decimal numeral that starts at <paramref name="from"/>
        /// and ends before <paramref name="limit"/> - digits, a point, digits,
        /// an exponent; at least one digit - as the nearest double, and where
        /// it ends. NaN when none starts there.
        /// </summary>
        public static double Decimal(string t, int from, int limit, out int end)
        {
            int i = from, len = limit;
            ulong w = 0;                                    // the digits as a whole number, while they fit
            BigInteger big = BigInteger.Zero;
            bool useBig = false;
            int nd = 0, fracDigits = 0, anyDigits = 0;
            for (; i < len && t[i] >= '0' && t[i] <= '9'; i++) { anyDigits++; Digit(t[i] - '0', ref w, ref big, ref useBig, ref nd); }
            if (i < len && t[i] == '.')
            {
                int j = i + 1;
                for (; j < len && t[j] >= '0' && t[j] <= '9'; j++) { anyDigits++; fracDigits++; Digit(t[j] - '0', ref w, ref big, ref useBig, ref nd); }
                if (anyDigits > 0) i = j;                   // "5." is a numeral, "." is not
            }
            end = from;
            if (anyDigits == 0) return double.NaN;
            long exp = 0;
            if (i < len && (t[i] == 'e' || t[i] == 'E'))
            {
                int j = i + 1;
                bool eneg = false;
                if (j < len && (t[j] == '+' || t[j] == '-')) { eneg = t[j] == '-'; j++; }
                int first = j;
                for (; j < len && t[j] >= '0' && t[j] <= '9'; j++) if (exp < 100000) exp = exp * 10 + (t[j] - '0');
                if (j > first) { i = j; if (eneg) exp = -exp; }
                else exp = 0;                               // "1e" and "1e+": the numeral ends before the e
            }
            end = i;
            if (nd == 0) return 0.0;
            long dexp = exp - fracDigits;
            if (!useBig && w < 9007199254740992UL && dexp >= -22 && dexp <= 22)
                return dexp >= 0 ? (long)w * Pow10[dexp] : (long)w / Pow10[-dexp];      // both exact, so one rounding: the nearest double
            if (dexp + nd > 400) return double.PositiveInfinity;
            if (dexp + nd < -400) return 0.0;
            BigInteger num = useBig ? big : (BigInteger)w;
            return dexp >= 0 ? Nearest(num * BigInteger.Pow(10, (int)dexp), BigInteger.One) : Nearest(num, BigInteger.Pow(10, (int)-dexp));
        }

        private static void Digit(int d, ref ulong w, ref BigInteger big, ref bool useBig, ref int nd)
        {
            if (nd == 0 && d == 0) return;                  // leading zeros
            nd++;
            if (useBig) { big = big * 10 + d; return; }
            if (nd <= 19) { w = w * 10 + (ulong)d; return; }
            useBig = true;
            big = (BigInteger)w * 10 + d;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>The double nearest to p / q (both above 0), a tie to the even one.</summary>
        private static double Nearest(BigInteger p, BigInteger q)
        {
            if (p.IsZero) return 0.0;
            int e = BitLength(p) - BitLength(q) - 53;       // p / q is about 2^(e + 53)
            BigInteger m, rem, den;
            for (;;)
            {
                if (e < -1074) e = -1074;
                den = e > 0 ? q << e : q;
                m = BigInteger.DivRem(e < 0 ? p << -e : p, den, out rem);
                if (!(m >> 53).IsZero) { e++; continue; }
                if (e > -1074 && (m >> 52).IsZero) { e--; continue; }
                break;
            }
            int c = (rem * 2).CompareTo(den);
            if (c > 0 || (c == 0 && !m.IsEven)) m += 1;
            long mant = (long)m;
            if (mant == (1L << 53)) { mant >>= 1; e++; }
            if (e > 971) return double.PositiveInfinity;
            if (mant < (1L << 52)) return BitConverter.Int64BitsToDouble(mant);         // below the smallest normal number
            return BitConverter.Int64BitsToDouble(((long)(e + 1075) << 52) | (mant & 0xFFFFFFFFFFFFFL));
        }

        private static int BitLength(BigInteger v)
        {
            byte[] b = v.ToByteArray();                     // little endian, a sign byte on top when needed
            int n = b.Length;
            while (n > 1 && b[n - 1] == 0) n--;
            int bits = (n - 1) * 8;
            for (int top = b[n - 1]; top != 0; top >>= 1) bits++;
            return bits;
        }

        /// <summary>
        /// parseInt(text, 16): the hexadecimal digits text starts with, after
        /// white space, a sign and "0x"; NaN when there are none.
        /// </summary>
        public static double ParseHex(string text)
        {
            if (text == null) return double.NaN;
            int i = 0, len = text.Length;
            while (i < len && IsSpace(text[i])) i++;
            bool neg = false;
            if (i < len && (text[i] == '+' || text[i] == '-')) { neg = text[i] == '-'; i++; }
            if (i + 1 < len && text[i] == '0' && (text[i + 1] == 'x' || text[i + 1] == 'X')) i += 2;
            int first = i;
            ulong w = 0;
            BigInteger big = BigInteger.Zero;
            for (; i < len; i++)
            {
                int d = HexDigit(text[i]);
                if (d < 0) break;
                if (i - first < 13) w = w * 16 + (ulong)d;  // 52 bits: exact as a double
                else { if (i - first == 13) big = w; big = big * 16 + d; }
            }
            if (i == first) return double.NaN;
            double v = i - first <= 13 ? (double)w : Nearest(big, BigInteger.One);
            return neg ? -v : v;
        }

        /// <summary>
        /// The double a decimal of at most fifteen digits stands for, given a
        /// double at most one step away from it; any other double as it is.
        ///
        /// .NET Framework reads a decimal one step off now and then - where
        /// the decimal lies almost half-way between two doubles - and a
        /// browser never does. Rounded to fifteen digits, such a double still
        /// names the decimal that was written, and reading that exactly gives
        /// what the browser has. A double that already is the one its
        /// fifteen digits stand for comes back unchanged, so on a runtime
        /// that reads exactly this changes nothing for decimals that short.
        /// </summary>
        public static double OfDecimal15(double d)
        {
            if (d == 0 || double.IsNaN(d) || double.IsInfinity(d)) return d;
            double a = Math.Abs(d);
            if (a < 1e15)
            {
                if (a == Math.Floor(a)) return d;           // a whole number: exact as it is
                for (int k = 1; k <= 9; k++)
                {
                    double r = Math.Floor(a * Pow10[k] + 0.5);
                    if (r >= 1e15) break;
                    if (r / Pow10[k] == a) return d;        // r and 10^k are exact, so this is how r / 10^k reads
                }
            }
            long m; int e;
            Split(a, out m, out e);
            int bitsOfM = 0;
            for (long t = m; t != 0; t >>= 1) bitsOfM++;
            int s = (int)Math.Floor((e + bitsOfM) * 0.30102999566398120) - 14;     // a x 10^-s has about fifteen digits
            BigInteger digits, ten15 = BigInteger.Pow(10, 15), ten14 = BigInteger.Pow(10, 14);
            for (;;)
            {
                BigInteger num = m, den = BigInteger.One;
                if (e >= 0) num <<= e; else den <<= -e;
                if (s < 0) num *= BigInteger.Pow(10, -s); else den *= BigInteger.Pow(10, s);
                digits = (num * 2 + den) / (den * 2);
                if (digits >= ten15) { s++; continue; }
                if (digits < ten14 && s > -400) { s--; continue; }
                break;
            }
            double v = s >= 0 ? Nearest(digits * BigInteger.Pow(10, s), BigInteger.One) : Nearest(digits, BigInteger.Pow(10, -s));
            if (v != a)
            {
                // further than one step: d never came from a decimal that short
                if (double.IsInfinity(v) || Math.Abs(BitConverter.DoubleToInt64Bits(v) - BitConverter.DoubleToInt64Bits(a)) > 1) return d;
            }
            return d < 0 ? -v : v;
        }

        // =================================================================
        // Math
        // =================================================================

        /// <summary>Math.round: the nearest whole number, a tie upwards (-2.5 gives -2, -0.2 gives -0).</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            double r = Math.Ceiling(x);
            return r - 0.5 > x ? r - 1.0 : r;
        }

        /// <summary>Math.max of two: NaN when either is, and +0 above -0.</summary>
        public static double Max(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a > b) return a;
            if (b > a) return b;
            return IsNegativeZero(a) ? b : a;
        }

        /// <summary>Math.min of two: NaN when either is, and -0 below +0.</summary>
        public static double Min(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a < b) return a;
            if (b < a) return b;
            return IsNegativeZero(a) ? a : b;
        }

        private static bool IsNegativeZero(double d)
        {
            return d == 0 && BitConverter.DoubleToInt64Bits(d) < 0;
        }

        /// <summary>
        /// Math.hypot of two, the way V8 works it out: both over the larger,
        /// the squares added with Kahan's correction, the root times the
        /// larger.
        /// </summary>
        public static double Hypot(double a, double b)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            double x = Math.Abs(a), y = Math.Abs(b);
            double max = x > y ? x : y;
            if (max == 0) return 0;
            double sum = 0, compensation = 0;
            double n = x / max;
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
            n = y / max;
            summand = n * n - compensation;
            preliminary = sum + summand;
            sum = preliminary;
            return Math.Sqrt(sum) * max;
        }

        // ----------------------------------------------------------------- Math.atan2
        //
        // Chromium's atan2 answers with the double nearest to the angle: so it did for every one
        // of some 78,000 ordinary pairs (tools/prow/dxf_golden.js keeps them, a list and many
        // more by hash; the fdlibm routine older engines ran is a step off for about one pair
        // in six). So does this one. The angle is worked out in whole numbers to P binary
        // places with a known error, and when both ends of that error round to the same
        // double, that is the answer; if they ever did not, the places are doubled. No tie can
        // happen: the angle of two numbers that are not 0 is never a double, nor half-way
        // between two.
        //
        // Where one number is more than 2^53 times the other, the browser's routine is one
        // division and an addition or two, in doubles, and that is followed to the letter
        // (FarApart): it shows among the smallest numbers, where a tie between two of them goes
        // to the even one and an angle too small to be a number is +0 on either side of the x
        // axis, and just left of straight up, where pi/2 and the ratio are added in two steps.
        //
        // What is not followed, because it cannot be seen from outside: the browser's routine
        // works to about 105 binary places. An angle that lies closer than that to half-way
        // between two doubles comes out as the other one there, now and then. That takes
        // numbers made for the purpose - the golden file keeps eight, and the test that says
        // this answers one step away for them - and an export could not show it: an angle is
        // written to four decimals.

        private sealed class Angles
        {
            public int P;                                   // places after the point
            public BigInteger Pi;
            public readonly BigInteger[] Atan = new BigInteger[9];     // atan(i / 8)
        }

        private static readonly Angles Angles192 = MakeAngles(192);
        private static readonly double Pi = Nearest(Angles192.Pi, BigInteger.One << 192),
                                       PiOver2 = Nearest(Angles192.Pi, BigInteger.One << 193),
                                       PiOver4 = Nearest(Angles192.Pi, BigInteger.One << 194),
                                       ThreePiOver4 = Nearest(Angles192.Pi * 3, BigInteger.One << 194);

        private static Angles MakeAngles(int p)
        {
            const int guard = 64;
            var t = new Angles { P = p };
            for (int i = 1; i <= 8; i++)
            {
                // Euler's series: atan x = x / (1 + x^2) * (1 + 2/3 y + 2/3 4/5 y^2 + ...), y = x^2 / (1 + x^2); here x = i / 8
                BigInteger term = ((BigInteger)(8 * i) << (p + guard)) / (64 + i * i), sum = term;
                for (int n = 1; !term.IsZero; n++)
                {
                    term = term * (2 * n * i * i) / ((BigInteger)(2 * n + 1) * (64 + i * i));
                    sum += term;
                }
                t.Atan[i] = sum >> guard;
                if (i == 8) t.Pi = sum >> (guard - 2);      // pi = 4 atan 1
            }
            return t;
        }

        private static readonly double TwoToMinus53 = BitConverter.Int64BitsToDouble(0x3CA0000000000000);
        // what pi/2 and pi are above their doubles, as doubles
        private static readonly double PiOver2Low = BitConverter.Int64BitsToDouble(0x3C91A62633145C07),
                                       PiLow = BitConverter.Int64BitsToDouble(0x3CA1A62633145C07);

        /// <summary>
        /// Math.atan2(y, x) as Chromium answers it: the double nearest to
        /// the angle; and where one number is more than 2^53 times the
        /// other, the browser's own few steps in doubles (see above for the
        /// one thing that is not the browser's).
        /// </summary>
        public static double Atan2(double y, double x)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
            bool down = BitConverter.DoubleToInt64Bits(y) < 0, left = BitConverter.DoubleToInt64Bits(x) < 0;      // -0 counts
            double r;
            if (y == 0) r = left ? Pi : 0.0;
            else if (x == 0) r = PiOver2;
            else if (double.IsInfinity(x)) r = double.IsInfinity(y) ? (left ? ThreePiOver4 : PiOver4) : (left ? Pi : 0.0);
            else if (double.IsInfinity(y)) r = PiOver2;
            else
            {
                double ay = Math.Abs(y), ax = Math.Abs(x);
                bool steep = ay > ax;
                double q = steep ? ax / ay : ay / ax;
                if (q >= TwoToMinus53) r = Angle(ay, ax, left);
                else if (!steep && !left && q == 0) return 0.0;                 // too small to be a number: +0, below the x axis too
                else r = FarApart(q, steep, left);
            }
            return down ? -r : r;
        }

        /// <summary>
        /// The angle where the smaller number over the larger, q, is below
        /// 2^-53: the constant it starts from and q, added as the browser
        /// adds them. Up and to the right, and to the left along the x axis,
        /// that always comes out as the constant itself.
        /// </summary>
        private static double FarApart(double q, bool steep, bool left)
        {
            if (steep) return left ? PiOver2 + (PiOver2Low + q) : PiOver2 - (q - PiOver2Low);
            return left ? Pi - (q - PiLow) : q;
        }

        /// <summary>The angle of the point (b, a), both above 0, mirrored in the y axis for left: between 0 and pi.</summary>
        private static double Angle(double a, double b, bool left)
        {
            long ma, mb; int ea, eb;
            Split(a, out ma, out ea);
            Split(b, out mb, out eb);
            int e = Math.Min(ea, eb);
            BigInteger wa = (BigInteger)ma << (ea - e), wb = (BigInteger)mb << (eb - e);       // a : b in whole numbers
            bool steep = wa > wb;                           // above 45 degrees: pi/2 less the angle of the other ratio
            BigInteger n = steep ? wb : wa, d = steep ? wa : wb;                               // q = n / d, 0 < q <= 1
            int i = (int)((n * 16 + d) / (d * 2));          // c = i / 8, the eighth nearest to q
            BigInteger rn = n * 8 - d * i, rd = d * 8 + n * i;                                 // atan q = atan c + atan r, r = (q - c) / (1 + q c)
            const int error = 1024;                         // more than the last places below can be out by, together
            Angles t = Angles192;
            for (;;)
            {
                int p = t.P;
                BigInteger r = (rn << p) / rd;              // |r| <= 1/16
                BigInteger u = (r * r) >> p;
                BigInteger f = BigInteger.One << p, power = f;                                 // atan r = r (1 - u/3 + u^2/5 - ...), u = r^2
                for (int k = 1; ; k++)
                {
                    power = (power * u) >> p;
                    if (power.IsZero) break;
                    if ((k & 1) == 1) f -= power / (2 * k + 1); else f += power / (2 * k + 1);
                }
                BigInteger num, den, slack;
                if (i == 0 && !steep && !left)
                {
                    // a small angle is q times a factor near 1: kept as a ratio, so that it is as exact however small it is
                    num = n * f; den = d << p; slack = n * error;
                }
                else
                {
                    BigInteger angle = t.Atan[i] + ((r * f) >> p);
                    if (steep) angle = (t.Pi >> 1) - angle;
                    if (left) angle = t.Pi - angle;
                    num = angle; den = BigInteger.One << p; slack = error;
                }
                double lo = Nearest(num - slack, den), hi = Nearest(num + slack, den);
                if (lo == hi || p >= 6144) return lo;
                t = MakeAngles(p * 2);
            }
        }

        /// <summary>ToInt32, what the operators &gt;&gt; and &amp; make of a number first: whole, modulo 2^32, NaN and the infinities 0.</summary>
        public static int ToInt32(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
            double t = x < 0 ? Math.Ceiling(x) : Math.Floor(x);
            double r = t % 4294967296.0;
            if (r < 0) r += 4294967296.0;
            return unchecked((int)(uint)r);
        }

        // =================================================================
        // text
        // =================================================================

        /// <summary>What JavaScript counts as white space (\s, and what trim() takes off): not the same list as .NET's.</summary>
        public static bool IsSpace(char c)
        {
            if (c <= ' ') return c == ' ' || (c >= '\t' && c <= '\r');
            if (c < '\u00a0') return false;
            return c == '\u00a0' || c == '\u1680' || (c >= '\u2000' && c <= '\u200a') || c == '\u2028' || c == '\u2029' ||
                   c == '\u202f' || c == '\u205f' || c == '\u3000' || c == '\ufeff';
        }

        /// <summary>String.prototype.trim.</summary>
        public static string Trim(string s)
        {
            if (s == null) return null;
            int a = 0, b = s.Length;
            while (a < b && IsSpace(s[a])) a++;
            while (b > a && IsSpace(s[b - 1])) b--;
            return a == 0 && b == s.Length ? s : s.Substring(a, b - a);
        }

        /// <summary>
        /// text.toUpperCase() as far as the letters A to Z go: every
        /// character whose upper case holds one of them is put in upper case,
        /// all others are left as they are. That is enough to ask whether the
        /// upper case holds a word of plain letters - all the page does with
        /// it - and, unlike ToUpperInvariant, it is the browser's answer on
        /// every runtime: "ß" is "SS", the dotless "ı" is "I", "ſ" is "S",
        /// "ﬁ" is "FI".
        /// </summary>
        public static string UpperLetters(string s)
        {
            if (s == null) return null;
            StringBuilder sb = null;                        // only when something changes
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                string up = null;
                if (c >= 'a' && c <= 'z') up = ((char)(c - 32)).ToString();
                else if (c >= '\u00df')
                {
                    switch (c)
                    {
                        case '\u00df': up = "SS"; break;
                        case '\u0131': up = "I"; break;
                        case '\u0149': up = "\u02bcN"; break;
                        case '\u017f': up = "S"; break;
                        case '\u01f0': up = "J\u030c"; break;
                        case '\u1e96': up = "H\u0331"; break;
                        case '\u1e97': up = "T\u0308"; break;
                        case '\u1e98': up = "W\u030a"; break;
                        case '\u1e99': up = "Y\u030a"; break;
                        case '\u1e9a': up = "A\u02be"; break;
                        case '\ufb00': up = "FF"; break;
                        case '\ufb01': up = "FI"; break;
                        case '\ufb02': up = "FL"; break;
                        case '\ufb03': up = "FFI"; break;
                        case '\ufb04': up = "FFL"; break;
                        case '\ufb05': case '\ufb06': up = "ST"; break;
                    }
                }
                if (up == null) { if (sb != null) sb.Append(c); continue; }
                if (sb == null) sb = new StringBuilder(s.Length + 8).Append(s, 0, i);
                sb.Append(up);
            }
            return sb == null ? s : sb.ToString();
        }
    }
}
