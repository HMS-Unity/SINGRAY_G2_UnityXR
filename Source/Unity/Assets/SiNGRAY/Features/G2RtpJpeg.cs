using System;
using System.IO;

namespace Singray.G2
{
    // RFC 2435 type 1. Every 16 x 16 MCU contains four Y blocks and one block each of Cb and Cr.
    // Encode an entropy scan directly: no JPEG headers or restart markers are sent in RTP.
    internal sealed class G2RtpJpeg
    {
        static readonly int[] Zigzag = {
            0,1,8,16,9,2,3,10,17,24,32,25,18,11,4,5,12,19,26,33,40,48,41,34,27,20,13,6,7,14,21,28,
            35,42,49,56,57,50,43,36,29,22,15,23,30,37,44,51,58,59,52,45,38,31,39,46,53,60,61,54,47,55,62,63
        };

        // ITU-T T.81 Annex K, in transmission order. RFC 2435 selects these standard tables by Q.
        static readonly byte[] QY = Hex("100b0c0e0c0a100e0d0e1211101318281a181616183123251d283a333d3c3933383740485c4e404457453738506d51575f626768673e4d71797064785c656763");
        static readonly byte[] QC = Hex("1112121815182f1a1a2f634238426363636363636363636363636363636363636363636363636363636363636363636363636363636363636363636363636363");
        static readonly int[] DcY = Codes("00010501010101010100000000000000000102030405060708090a0b");
        static readonly int[] AcY = Codes("0002010303020403050504040000017d01020300041105122131410613516107227114328191a1082342b1c11552d1f02433627282090a161718191a25262728292a3435363738393a434445464748494a535455565758595a636465666768696a737475767778797a838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6c7c8c9cad2d3d4d5d6d7d8d9dae1e2e3e4e5e6e7e8e9eaf1f2f3f4f5f6f7f8f9fa");
        static readonly int[] DcC = Codes("00030101010101010101010000000000000102030405060708090a0b");
        static readonly int[] AcC = Codes("00020102040403040705040400010277000102031104052131061241510761711322328108144291a1b1c109233352f0156272d10a162434e125f11718191a262728292a35363738393a434445464748494a535455565758595a636465666768696a737475767778797a82838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6c7c8c9cad2d3d4d5d6d7d8d9dae2e3e4e5e6e7e8e9eaf2f3f4f5f6f7f8f9fa");

        static byte[] Hex(string text)
        {
            var bytes = new byte[text.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
            return bytes;
        }

        static int[] Codes(string description)
        {
            byte[] table = Hex(description);
            var symbols = new int[256];
            int code = 0, at = 16;
            for (int length = 1; length <= 16; length++)
            {
                for (int n = 0; n < table[length - 1]; n++)
                    symbols[table[at++]] = (code++ << 5) | length;
                code <<= 1;
            }
            return symbols;
        }

        readonly float[][] blocks = { new float[64], new float[64], new float[64], new float[64], new float[64], new float[64] };
        readonly float[] work = new float[64], yScale = new float[64], cScale = new float[64];
        readonly int[] values = new int[64];
        readonly MemoryStream scan = new MemoryStream();
        int bitCount, pending;

        // Input uses packed RGB24 with the first row at the bottom, matching Unity ReadPixels.
        public byte[] Encode(byte[] rgb, int width, int height, int quality)
        {
            if (width < 16 || height < 16 || width > 2040 || height > 2040 || ((width | height) & 15) != 0 ||
                rgb == null || rgb.Length != width * height * 3 || quality < 1 || quality > 99)
                throw new ArgumentException("Invalid RGB24 frame dimensions or JPEG quality.");
            int scale = quality < 50 ? 5000 / quality : 200 - 2 * quality;
            for (int i = 0; i < 64; ++i)
            {
                yScale[i] = 1f / Math.Max(1, Math.Min(255, (QY[i] * scale + 50) / 100));
                cScale[i] = 1f / Math.Max(1, Math.Min(255, (QC[i] * scale + 50) / 100));
            }
            scan.SetLength(0);
            pending = bitCount = 0;
            int yDc = 0, cbDc = 0, crDc = 0;
            for (int my = 0; my < height; my += 16)
            for (int mx = 0; mx < width; mx += 16)
            {
                Array.Clear(blocks[4], 0, 64);
                Array.Clear(blocks[5], 0, 64);
                for (int y = 0; y < 16; ++y)
                {
                    int p = ((height - 1 - my - y) * width + mx) * 3;
                    for (int x = 0; x < 16; ++x)
                    {
                        int r = rgb[p++], g = rgb[p++], b = rgb[p++];
                        blocks[(y >> 3) * 2 + (x >> 3)][(y & 7) * 8 + (x & 7)] = .299f*r + .587f*g + .114f*b - 128f;
                        int c = (y >> 1) * 8 + (x >> 1);
                        blocks[4][c] += (-.168736f*r - .331264f*g + .5f*b) * .25f;
                        blocks[5][c] += (.5f*r - .418688f*g - .081312f*b) * .25f;
                    }
                }
                for (int n = 0; n < 4; ++n) Block(blocks[n], yScale, DcY, AcY, ref yDc);
                Block(blocks[4], cScale, DcC, AcC, ref cbDc);
                Block(blocks[5], cScale, DcC, AcC, ref crDc);
            }
            if (bitCount != 0) Bits(0xff, 8 - bitCount);
            return scan.ToArray();
        }

        // Orthonormal one-dimensional DCT. Mirror pairs reduce the number of multiplies.
        static void Dct(float[] source, float[] dest, int start, int stride)
        {
            float a=source[start], b=source[start+stride], c=source[start+2*stride], d=source[start+3*stride];
            float e=source[start+4*stride], f=source[start+5*stride], g=source[start+6*stride], h=source[start+7*stride];
            float s0=a+h, s1=b+g, s2=c+f, s3=d+e, t0=a-h, t1=b-g, t2=c-f, t3=d-e;
            const float k1=.49039264f, k2=.46193977f, k3=.41573481f, k4=.35355339f;
            const float k5=.27778512f, k6=.19134172f, k7=.09754516f;
            dest[start] = k4*(s0+s1+s2+s3);
            dest[start+stride] = k1*t0+k3*t1+k5*t2+k7*t3;
            dest[start+2*stride] = k2*(s0-s3)+k6*(s1-s2);
            dest[start+3*stride] = k3*t0-k7*t1-k1*t2-k5*t3;
            dest[start+4*stride] = k4*(s0-s1-s2+s3);
            dest[start+5*stride] = k5*t0-k1*t1+k7*t2+k3*t3;
            dest[start+6*stride] = k6*(s0-s3)-k2*(s1-s2);
            dest[start+7*stride] = k7*t0-k5*t1+k3*t2-k1*t3;
        }

        void Block(float[] block, float[] scale, int[] dc, int[] ac, ref int previous)
        {
            for (int i = 0; i < 8; ++i) Dct(block, work, i*8, 1);
            for (int i = 0; i < 8; ++i) Dct(work, block, i, 8);
            for (int i = 0; i < 64; ++i)
            {
                float f = block[Zigzag[i]] * scale[i];
                values[i] = (int)(f >= 0 ? f + .5f : f - .5f);
            }
            Value(dc, 0, values[0] - previous);
            previous = values[0];
            int zeros = 0;
            for (int i = 1; i < 64; ++i)
            {
                if (values[i] == 0) { ++zeros; continue; }
                while (zeros >= 16) { Huff(ac[0xf0]); zeros -= 16; }
                Value(ac, zeros, values[i]);
                zeros = 0;
            }
            if (zeros != 0) Huff(ac[0]);
        }

        void Value(int[] codes, int zeros, int value)
        {
            int size = 0;
            for (int v = Math.Abs(value); v != 0; v >>= 1) ++size;
            Huff(codes[(zeros << 4) | size]);
            if (size != 0) Bits(value >= 0 ? value : value - 1, size);
        }

        void Huff(int code) => Bits(code >> 5, code & 31);

        void Bits(int bits, int length)
        {
            pending = (pending << length) | (bits & ((1 << length) - 1));
            bitCount += length;
            while (bitCount >= 8)
            {
                byte b = (byte)(pending >> (bitCount - 8));
                scan.WriteByte(b);
                if (b == 255) scan.WriteByte(0);
                bitCount -= 8;
            }
        }
    }
}
