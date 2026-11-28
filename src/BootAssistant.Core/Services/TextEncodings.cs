using System.Globalization;
using System.Text;

namespace BootAssistant.Core.Services;

/// <summary>
/// Text encoding detection and conversion helper.
/// Distinguishes UTF-8 with BOM, strict UTF-8 without BOM, system ANSI (e.g. GBK), and OEM console encodings.
/// </summary>
public static class TextEncodings
{
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static Encoding? _ansi;
    private static Encoding? _oem;

    static TextEncodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding Ansi => _ansi ??= ResolveCodePage(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);

    public static Encoding Oem => _oem ??= ResolveCodePage(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);

    private static Encoding ResolveCodePage(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch
        {
            return new UTF8Encoding(false);
        }
    }

    public static string ReadAuto(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return DecodeBytes(bytes);
    }

    public static string DecodeBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }

        try
        {
            return StrictUtf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Ansi.GetString(bytes);
        }
    }

    /// <summary>
    /// Decodes a chunk or line emitted by a child process stdout/stderr pipe, preferring valid UTF-8 and falling back to OEM/ANSI.
    /// </summary>
    public static string DecodeProcessOutput(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }

        try
        {
            return StrictUtf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Oem.GetString(bytes);
        }
    }

    /// <summary>
    /// Checks whether a file is saved as UTF-8 *without* BOM while containing non-ASCII characters.
    /// Windows PowerShell 5.1 misinterprets UTF-8 without BOM as system ANSI (e.g. GBK), causing garbled text or syntax errors.
    /// </summary>
    public static bool IsUtf8WithoutBomContainingNonAscii(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return false; // Has UTF-8 BOM
            }

            bool hasNonAscii = false;
            foreach (byte b in bytes)
            {
                if (b > 0x7F)
                {
                    hasNonAscii = true;
                    break;
                }
            }

            if (!hasNonAscii)
            {
                return false;
            }

            _ = StrictUtf8NoBom.GetString(bytes);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
