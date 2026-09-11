using System.Globalization;
using System.Text;

namespace BootAssistant.Services;

/// <summary>
/// 文本编码辅助。Windows 的 cmd.exe 按系统 ANSI 代码页解析 .bat 文件，
/// 因此写 bat 时优先使用系统 ANSI 编码；当内容无法用 ANSI 表示时退化为带 BOM 的 UTF-8。
/// 读取时优先识别 BOM，其次尝试严格的 UTF-8，最后按系统 ANSI 解析。
/// </summary>
public static class TextEncodings
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static TextEncodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static Encoding? _ansi;

    public static Encoding Ansi => _ansi ??= CreateAnsi();

    private static Encoding CreateAnsi()
    {
        try
        {
            int codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return Encoding.GetEncoding(codePage);
        }
        catch
        {
            return new UTF8Encoding(false);
        }
    }

    /// <summary>判断文本能否无损地使用 ANSI 编码保存。</summary>
    public static bool CanRoundTrip(string text)
    {
        try
        {
            return Ansi.GetString(Ansi.GetBytes(text)) == text;
        }
        catch
        {
            return false;
        }
    }

    public static string Read(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return Decode(bytes);
    }

    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        // 无 BOM：先按严格 UTF-8 试解码（VS Code 等编辑器保存的中文 ps1 通常是这种），
        // 若不是合法 UTF-8 再按系统 ANSI（中文 Windows 为 GBK）解析。
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Ansi.GetString(bytes);
        }
    }

    public static void Write(string path, string text)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (CanRoundTrip(text))
        {
            File.WriteAllText(path, text, Ansi);
        }
        else
        {
            File.WriteAllText(path, text, new UTF8Encoding(true));
        }
    }
}
