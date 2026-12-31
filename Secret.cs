using System.Security.Cryptography;
using System.Text;

namespace McLauncherWpf;

/// <summary>
/// 敏感字符串存取：DPAPI（CurrentUser）加密写进 config.json，读取时解密。
/// 存储格式为 "dpapi:" + Base64；不带前缀的值视为旧版明文直接使用。
/// 另提供日志 / 状态栏统一打码 <see cref="Mask"/>。
/// </summary>
public static class Secret
{
    private const string Prefix = "dpapi:";

    /// <summary>加密为可写进 config.json 的字符串；空值原样返回。</summary>
    public static string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain))
            return string.Empty;

        try
        {
            var bytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(bytes);
        }
        catch
        {
            // DPAPI 不可用时不阻断保存：退回明文（无前缀），下次读取仍可用
            return plain;
        }
    }

    /// <summary>
    /// 解密存储值。旧版明文直接返回；"dpapi:" 前缀解密失败返回空串
    /// （调用方按未登录处理并清空）。
    /// </summary>
    public static string Open(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
            return string.Empty;

        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            return stored; // 旧版明文

        try
        {
            var bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(stored[Prefix.Length..]),
                null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty; // 解密失败 = 按未登录处理
        }
    }

    /// <summary>日志 / 状态栏打码：保留前 4 后 4，中间用 *** 代替。</summary>
    public static string MaskSecret(string? s)
    {
        if (string.IsNullOrEmpty(s))
            return string.Empty;

        if (s.Length <= 8)
            return "***";

        return s[..4] + "***" + s[^4..];
    }

    /// <summary><see cref="MaskSecret"/> 的别名，便于旧调用点。</summary>
    public static string Mask(string? s) => MaskSecret(s);
}
