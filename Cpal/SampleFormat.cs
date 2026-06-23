using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Cpal;

public enum SampleFormat
{
    I8,
    I16,
    I24,
    I32,
    I64,
    U8,
    U16,
    U24,
    U32,
    U64,
    F32,
    F64,
    DsdU8,
    DsdU16,
    DsdU32,
}

public readonly record struct I24(int Value);

public readonly record struct U24(uint Value);

public interface ISizedSample<TSelf>
    where TSelf : unmanaged, ISizedSample<TSelf>
{
    static abstract SampleFormat Format { get; }
}

public static class SampleFormatExtensions
{
    internal const byte DsdEquilibriumByte = 0x69;
    internal const byte U8EquilibriumByte = 0x80;

    public static int SampleSize(this SampleFormat format)
    {
        return format switch
        {
            SampleFormat.I8 or SampleFormat.U8 or SampleFormat.DsdU8 => sizeof(byte),
            SampleFormat.I16 or SampleFormat.U16 or SampleFormat.DsdU16 => sizeof(short),
            SampleFormat.I24 or SampleFormat.U24 => sizeof(int),
            SampleFormat.I32 or SampleFormat.U32 or SampleFormat.F32 or SampleFormat.DsdU32 => sizeof(int),
            SampleFormat.I64 or SampleFormat.U64 or SampleFormat.F64 => sizeof(long),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
    }

    public static int BitsPerSample(this SampleFormat format)
    {
        return format switch
        {
            SampleFormat.I8 or SampleFormat.U8 => 8,
            SampleFormat.I16 or SampleFormat.U16 => 16,
            SampleFormat.I24 or SampleFormat.U24 => 24,
            SampleFormat.I32 or SampleFormat.U32 or SampleFormat.F32 => 32,
            SampleFormat.I64 or SampleFormat.U64 or SampleFormat.F64 => 64,
            SampleFormat.DsdU8 or SampleFormat.DsdU16 or SampleFormat.DsdU32 => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
    }

    public static bool IsInt(this SampleFormat format)
    {
        return format is SampleFormat.I8 or SampleFormat.I16 or SampleFormat.I24 or SampleFormat.I32 or SampleFormat.I64;
    }

    public static bool IsUInt(this SampleFormat format)
    {
        return format is SampleFormat.U8 or SampleFormat.U16 or SampleFormat.U24 or SampleFormat.U32 or SampleFormat.U64;
    }

    public static bool IsFloat(this SampleFormat format)
    {
        return format is SampleFormat.F32 or SampleFormat.F64;
    }

    public static bool IsDsd(this SampleFormat format)
    {
        return format is SampleFormat.DsdU8 or SampleFormat.DsdU16 or SampleFormat.DsdU32;
    }

    public static string ToDisplayString(this SampleFormat format)
    {
        return format switch
        {
            SampleFormat.I8 => "i8",
            SampleFormat.I16 => "i16",
            SampleFormat.I24 => "i24",
            SampleFormat.I32 => "i32",
            SampleFormat.I64 => "i64",
            SampleFormat.U8 => "u8",
            SampleFormat.U16 => "u16",
            SampleFormat.U24 => "u24",
            SampleFormat.U32 => "u32",
            SampleFormat.U64 => "u64",
            SampleFormat.F32 => "f32",
            SampleFormat.F64 => "f64",
            SampleFormat.DsdU8 => "dsdu8",
            SampleFormat.DsdU16 => "dsdu16",
            SampleFormat.DsdU32 => "dsdu32",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
    }

    public static SampleFormat FromSampleType<TSample>()
        where TSample : unmanaged
    {
        var type = typeof(TSample);

        if (type == typeof(sbyte))
        {
            return SampleFormat.I8;
        }

        if (type == typeof(short))
        {
            return SampleFormat.I16;
        }

        if (type == typeof(I24))
        {
            return SampleFormat.I24;
        }

        if (type == typeof(int))
        {
            return SampleFormat.I32;
        }

        if (type == typeof(long))
        {
            return SampleFormat.I64;
        }

        if (type == typeof(byte))
        {
            return SampleFormat.U8;
        }

        if (type == typeof(ushort))
        {
            return SampleFormat.U16;
        }

        if (type == typeof(U24))
        {
            return SampleFormat.U24;
        }

        if (type == typeof(uint))
        {
            return SampleFormat.U32;
        }

        if (type == typeof(ulong))
        {
            return SampleFormat.U64;
        }

        if (type == typeof(float))
        {
            return SampleFormat.F32;
        }

        if (type == typeof(double))
        {
            return SampleFormat.F64;
        }

        throw new CpalException(
            ErrorKind.UnsupportedOperation,
            $"Sample type '{type.FullName}' is not mapped to a CPAL sample format.");
    }

    internal static void FillEquilibrium(Span<byte> buffer, SampleFormat sampleFormat)
    {
        buffer.Clear();

        switch (sampleFormat)
        {
            case SampleFormat.U8:
                buffer.Fill(U8EquilibriumByte);
                break;
            case SampleFormat.DsdU8:
            case SampleFormat.DsdU16:
            case SampleFormat.DsdU32:
                buffer.Fill(DsdEquilibriumByte);
                break;
            case SampleFormat.U16:
                MemoryMarshal.Cast<byte, ushort>(buffer).Fill(0x8000);
                break;
            case SampleFormat.U24:
                MemoryMarshal.Cast<byte, uint>(buffer).Fill(0x0080_0000);
                break;
            case SampleFormat.U32:
                MemoryMarshal.Cast<byte, uint>(buffer).Fill(0x8000_0000);
                break;
            case SampleFormat.U64:
                MemoryMarshal.Cast<byte, ulong>(buffer).Fill(0x8000_0000_0000_0000);
                break;
        }
    }
}
