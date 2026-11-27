using System.Globalization;
using System.Numerics;
using System.Text;

namespace TXZRemote.Core.Tts;

public static class EdgeToken
{
    public const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    public const string ClientVersion = "2-143.0.3650.75";

    private static readonly uint[] Sha256Initial =
    [
        0x6a09e667u, 0xbb67ae85u, 0x3c6ef372u, 0xa54ff53au,
        0x510e527fu, 0x9b05688cu, 0x1f83d9abu, 0x5be0cd19u
    ];

    private static readonly uint[] Sha256State =
    [
        0xfd9fbea2u, 0x91243ce7u, 0xbe499094u, 0xcd2e1e0au,
        0x6c006f49u, 0x04bd35abu, 0xfeb0a7e4u, 0x03effbd2u
    ];

    private static readonly uint[] Sha256Schedule =
    [
        0xeb24bf9eu, 0x1558691fu, 0xa0c09ee2u, 0x0cfa32bau,
        0xa622ee8cu, 0xd1dd9491u, 0xc0dd25a0u, 0xf9e70ab6u,
        0xf0c31573u, 0x7058ce4eu, 0x7188e606u, 0x00e5ab33u,
        0xd258b060u, 0x72766564u
    ];

    private static readonly uint[] Sha256RoundConstants =
    [
        0x428a2f98u, 0x71374491u, 0xb5c0fbcFu, 0xe9b5dba5u,
        0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
        0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u,
        0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
        0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu,
        0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
        0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u,
        0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
        0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u,
        0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
        0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u,
        0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
        0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u,
        0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
        0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u,
        0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
    ];

    private static readonly uint[] Sha256BlockConstants = BuildBlockConstants();

    private const uint Sha256Adjustment = 0xc9dc06a7u;
    private const uint Sha256Sigma0Adjustment = 0x059c0b80u;
    private const uint Sha256Sigma1Adjustment = 0x000b92c0u;

    private static readonly (uint First, uint Second)[] Cs64Coefficients =
    [
        (0xe82e91b1u, 0xb32700d0u),
        (0x44de24c6u, 0x88dff51du),
        (0x3beb65bcu, 0x29514038u),
        (0xc89c5933u, 0xb328cbdfu),
        (0x8d1ec211u, 0xd405b4d5u),
        (0x314ef5d5u, 0x26e55f3cu),
        (0xe92491b1u, 0x607801c6u),
        (0xf0a5b9d5u, 0x82b2c1fbu),
        (0x06064cf3u, 0xfa51a3dau),
        (0xda79fa60u, 0x207cc464u),
        (0xbed20560u, 0x3c3c74f3u),
        (0x89f9c9f8u, 0xd2d14b61u),
        (0x35fa38c6u, 0xbb04a2c1u),
        (0xcb49e3c6u, 0xc5626167u)
    ];

    private const uint Cs64Factor = 0x82893933u;
    private const uint Cs64Adjustment0 = 0xf2f90b1au;
    private const uint Cs64Adjustment1 = 0x0b1a0000u;

    public static string SaltString(long timestampSeconds)
    {
        var seconds =
            new BigInteger(timestampSeconds) + new BigInteger(11_644_473_600L);
        var rounded = seconds - (seconds % 300);
        return (rounded * 10_000_000).ToString(CultureInfo.InvariantCulture) +
               TrustedClientToken;
    }

    public static string SaltString(double timestampSeconds)
    {
        return SaltString(FloorToLongSeconds(timestampSeconds));
    }

    public static string Value(long timestampSeconds)
    {
        var salt = Encoding.UTF8.GetBytes(SaltString(timestampSeconds));
        var digest = CustomSha256Digest(salt);
        var (a, b) = Cs64Digest(salt, digest);
        return $"{HexLe32(a, b)}-{Hex(digest)}";
    }

    public static string Value(double timestampSeconds)
    {
        return Value(FloorToLongSeconds(timestampSeconds));
    }

    public static string Value()
    {
        return Value(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    public static string EdgeTokenValue(long timestampSeconds)
    {
        return Value(timestampSeconds);
    }

    public static string EdgeTokenValue(double timestampSeconds)
    {
        return Value(timestampSeconds);
    }

    private static long FloorToLongSeconds(double timestampSeconds)
    {
        if (!double.IsFinite(timestampSeconds) ||
            timestampSeconds < long.MinValue ||
            timestampSeconds > long.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timestampSeconds),
                timestampSeconds,
                "Timestamp seconds must be finite and fit in Int64.");
        }

        return (long)Math.Floor(timestampSeconds);
    }

    private static uint Add32(params uint[] values)
    {
        var result = 0u;
        foreach (var value in values)
        {
            result = unchecked(result + value);
        }

        return result;
    }

    private static uint Sub32(uint left, uint right)
    {
        return unchecked(left - right);
    }

    private static uint Mul32(uint left, uint right)
    {
        return unchecked(left * right);
    }

    private static uint Rotr(uint value, int amount)
    {
        return BitOperations.RotateRight(value, amount);
    }

    private static uint Rol16(uint value)
    {
        return BitOperations.RotateLeft(value, 16);
    }

    private static uint Sigma0(uint value)
    {
        return (value >> 7) ^
               (value << 25) ^
               (value >> 18) ^
               (value << 14) ^
               (value >> 3);
    }

    private static uint Sigma1(uint value)
    {
        return (value >> 17) ^
               (value << 15) ^
               (value >> 19) ^
               (value << 13) ^
               (value >> 10);
    }

    private static uint[] Sha256Rounds(
        uint[] state,
        uint[] words,
        int firstRound = 0)
    {
        var a = state[0];
        var b = state[1];
        var c = state[2];
        var d = state[3];
        var e = state[4];
        var f = state[5];
        var g = state[6];
        var h = state[7];
        var constants = firstRound == 14
            ? Sha256BlockConstants
            : Sha256RoundConstants;

        for (var index = firstRound; index < 64; index++)
        {
            var s1 = Rotr(e, 6) ^ Rotr(e, 11) ^ Rotr(e, 25);
            var ch = (e & f) ^ (~e & g);
            var temp1 = Add32(h, s1, ch, constants[index], words[index]);
            var s0 = Rotr(a, 2) ^ Rotr(a, 13) ^ Rotr(a, 22);
            var maj = (a & b) ^ (a & c) ^ (b & c);
            var temp2 = Add32(s0, maj);
            h = g;
            g = f;
            f = e;
            e = Add32(d, temp1);
            d = c;
            c = b;
            b = a;
            a = Add32(temp1, temp2);
        }

        return [a, b, c, d, e, f, g, h];
    }

    private static void ExpandSchedule(uint[] words, int firstWord = 16)
    {
        for (var index = firstWord; index < 64; index++)
        {
            var x = words[index - 2];
            var y = words[index - 15];
            var s1 = Sigma1(x);
            var s0 = Sigma0(y);
            words[index] = Add32(
                s1,
                words[index - 7],
                s0,
                words[index - 16]);
        }
    }

    private static uint BigEndian24(byte[] bytes, int offset)
    {
        return ((uint)bytes[offset] << 16) |
               ((uint)bytes[offset + 1] << 8) |
               bytes[offset + 2];
    }

    private static uint BigEndian32(byte[] bytes, int offset)
    {
        return ((uint)bytes[offset] << 24) |
               ((uint)bytes[offset + 1] << 16) |
               ((uint)bytes[offset + 2] << 8) |
               bytes[offset + 3];
    }

    private static uint LittleEndian32(byte[] bytes, int offset)
    {
        return bytes[offset] |
               ((uint)bytes[offset + 1] << 8) |
               ((uint)bytes[offset + 2] << 16) |
               ((uint)bytes[offset + 3] << 24);
    }

    private static uint[] Sha256Init(byte[] salt)
    {
        var words = new uint[64];
        words[14] = BigEndian24(salt, 0);
        words[15] = BigEndian32(salt, 3);

        for (var index = 16; index < 30; index++)
        {
            var value = Sha256Schedule[index - 16];
            var s1 = Sigma1(words[index - 2]);
            value = Add32(
                value,
                index == 16
                    ? s1 ^ Sha256Sigma1Adjustment
                    : s1);
            if (index - 7 >= 14)
            {
                value = Add32(value, words[index - 7]);
            }

            if (index - 15 >= 14)
            {
                var s0 = Sigma0(words[index - 15]);
                value = Add32(
                    value,
                    index == 29
                        ? s0 ^ Sha256Sigma0Adjustment
                        : s0);
            }

            words[index] = value;
        }

        words[30] = Sub32(
            Add32(
                Sigma1(words[28]),
                words[23],
                Sigma0(words[15]),
                words[14],
                Sha256Adjustment),
            Sha256RoundConstants[14]);
        ExpandSchedule(words, 31);

        var working = Sha256Rounds(Sha256State, words, firstRound: 14);
        var output = new uint[8];
        for (var index = 0; index < output.Length; index++)
        {
            output[index] = Add32(Sha256Initial[index], working[index]);
        }

        return output;
    }

    private static int PositiveModulo(int value, int modulus)
    {
        var remainder = value % modulus;
        return remainder >= 0 ? remainder : remainder + modulus;
    }

    private static byte[] CustomSha256Digest(byte[] salt)
    {
        var length = 57 + salt.Length;
        var padded = new List<byte>(length + 16);
        padded.AddRange(salt.Skip(7));
        padded.Add(0x80);
        var zeroCount = PositiveModulo(55 - length, 64);
        for (var index = 0; index < zeroCount; index++)
        {
            padded.Add(0);
        }

        var bitLength = (ulong)length * 8UL;
        for (var shift = 56; shift >= 0; shift -= 8)
        {
            padded.Add((byte)((bitLength >> shift) & 0xffUL));
        }

        var bytes = padded.ToArray();
        var state = Sha256Init(salt[..7]);
        for (var offset = 0; offset < bytes.Length; offset += 64)
        {
            var words = new uint[64];
            for (var index = 0; index < 16; index++)
            {
                words[index] = BigEndian32(bytes, offset + (index * 4));
            }

            ExpandSchedule(words);
            var working = Sha256Rounds(state, words);
            for (var index = 0; index < state.Length; index++)
            {
                state[index] = Add32(state[index], working[index]);
            }
        }

        var output = new byte[32];
        for (var index = 0; index < state.Length; index++)
        {
            var word = state[index];
            output[index * 4] = (byte)((word >> 24) & 0xffu);
            output[index * 4 + 1] = (byte)((word >> 16) & 0xffu);
            output[index * 4 + 2] = (byte)((word >> 8) & 0xffu);
            output[index * 4 + 3] = (byte)(word & 0xffu);
        }

        return output;
    }

    private static uint[] LittleEndianWordsEven(byte[] salt)
    {
        var bytes = new List<byte>(salt.Length + 4) { 0 };
        bytes.AddRange(salt);
        while (bytes.Count % 4 != 0)
        {
            bytes.Add(0);
        }

        var byteArray = bytes.ToArray();
        var words = new List<uint>(byteArray.Length / 4 + 1);
        for (var offset = 0; offset < byteArray.Length; offset += 4)
        {
            words.Add(
                byteArray[offset] |
                ((uint)byteArray[offset + 1] << 8) |
                ((uint)byteArray[offset + 2] << 16) |
                ((uint)byteArray[offset + 3] << 24));
        }

        if (words.Count % 2 != 0)
        {
            words.Add(0);
        }

        return words.ToArray();
    }

    private static (uint First, uint Second) Cs64Digest(
        byte[] salt,
        byte[] digest)
    {
        var keyA = LittleEndian32(digest, 0) | 1u;
        var keyB = LittleEndian32(digest, 4) | 1u;
        var factors = new[]
        {
            Mul32(keyA, Cs64Factor),
            Mul32(keyB, Cs64Factor)
        };

        var terms = new List<uint>(32);
        var offsets = new List<uint>(32);
        for (var index = 0; index < Cs64Coefficients.Length; index++)
        {
            var coefficient = Cs64Coefficients[index];
            terms.Add(Mul32(coefficient.First, factors[index % 2]));
            offsets.Add(coefficient.Second);
        }

        var words = LittleEndianWordsEven(salt);
        for (var index = 0; index < words.Length; index++)
        {
            var word = words[index];
            var term = Mul32(word, index % 2 == 0 ? keyA : keyB);
            var offset = Mul32(
                Rol16(word),
                index % 2 == 0 ? 0xef0569fbu : 0xc31713dbu);
            if (index == 0)
            {
                term = Add32(term, Mul32(Cs64Adjustment0, factors[0]));
                offset = Add32(offset, Cs64Adjustment1);
            }

            terms.Add(term);
            offsets.Add(offset);
        }

        var swapAcc = 0u;
        var swapLast = 0u;
        var state = 0u;
        var acc = 0u;
        for (var index = 0; index < terms.Count; index += 2)
        {
            var x = terms[index];
            var y = terms[index + 1];

            var t = Rol16(Add32(offsets[index], x));
            var q = Mul32(t, 0x76f50f34u);
            swapAcc = Add32(
                swapAcc,
                Mul32(Rol16(q), 0xc3efea97u),
                q);

            t = Rol16(Add32(offsets[index + 1], y));
            q = Mul32(t, 0x1881ce3cu);
            swapLast = Add32(Mul32(Rol16(q), 0x35bd1ec9u), q);
            swapAcc = Add32(swapAcc, swapLast);

            state = Add32(Mul32(state, keyA), x);
            state = Mul32(Rol16(state), 0xcf98b111u);
            state = Mul32(Rol16(state), 0x87085b9fu);
            state = Mul32(Rol16(state), 0x12ceb96du);
            state = Mul32(Rol16(state), 0x257e1d83u);
            acc = Add32(acc, state);

            t = Add32(Mul32(state, keyB), y);
            t = Mul32(Rol16(t), 0xa27416f5u);
            t = Mul32(Rol16(t), 0xd38396ffu);
            state = Mul32(
                Rol16(Mul32(Rol16(t), 0x7c932b89u)),
                0xbfa49f69u);
            acc = Add32(acc, state);
        }

        return (swapLast ^ state, swapAcc ^ acc);
    }

    private static uint[] BuildBlockConstants()
    {
        var values = (uint[])Sha256RoundConstants.Clone();
        values[14] = Sha256Adjustment;
        return values;
    }

    private static string Hex(byte[] bytes)
    {
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var value in bytes)
        {
            builder.Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    private static string HexLe32(uint a, uint b)
    {
        var bytes = new byte[8];
        for (var wordIndex = 0; wordIndex < 2; wordIndex++)
        {
            var word = wordIndex == 0 ? a : b;
            bytes[wordIndex * 4] = (byte)(word & 0xffu);
            bytes[wordIndex * 4 + 1] = (byte)((word >> 8) & 0xffu);
            bytes[wordIndex * 4 + 2] = (byte)((word >> 16) & 0xffu);
            bytes[wordIndex * 4 + 3] = (byte)((word >> 24) & 0xffu);
        }

        return Hex(bytes);
    }
}
