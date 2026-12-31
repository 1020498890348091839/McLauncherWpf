using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace McLauncherWpf;

/// <summary>
/// 赞助激活码白名单与哈希工具：
/// 读取随程序分发的 sponsor_hashes.txt（每行一个 SHA-256 hex，空行与 # 开头的注释行忽略）。
/// 激活码格式为 "MCL-" + Base64；只比对激活码的 SHA-256，明文不落盘。
/// 白名单是本地明文文件，仅用于离线校验正式激活码，不具备强防篡改能力。
/// </summary>
public static class SponsorStore
{
    /// <summary>白名单文件名（位于 exe 同目录，构建时从仓库根目录复制）。</summary>
    public const string FileName = "sponsor_hashes.txt";

    /// <summary>激活码固定前缀。</summary>
    public const string CodePrefix = "MCL-";

    /// <summary>白名单文件路径：与启动器 exe 同目录（随程序分发）。</summary>
    public static string WhitelistPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// 基础格式校验：必须以 "MCL-" 开头，前缀之后是合法的 Base64（带可选 = 填充）。
    /// 不检查白名单，也不做任何磁盘写入。
    /// </summary>
    public static bool IsFormatValid(string? code)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 1024)
            return false;

        if (!code.StartsWith(CodePrefix, StringComparison.Ordinal))
            return false;

        var payload = code[CodePrefix.Length..];
        if (payload.Length == 0)
            return false;

        // 解码后长度不超过输入长度：栈上按输入长度分配即可，外层已限制最大 1024 字符
        Span<byte> buffer = stackalloc byte[payload.Length];
        return Convert.TryFromBase64String(payload, buffer, out var written) && written > 0;
    }

    /// <summary>激活码的 SHA-256（UTF-8 字节，小写 hex）。调用方应先 Trim 去除首尾空白。</summary>
    public static string HashCode(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    /// <summary>
    /// 读取白名单为哈希集合（统一小写）。文件缺失、无权限或读取失败时返回空集合，
    /// 不抛出异常；每次调用重新读取，便于替换白名单文件后立即生效。
    /// </summary>
    public static HashSet<string> LoadHashes(string? path = null)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var file = string.IsNullOrEmpty(path) ? WhitelistPath : path;
            if (!File.Exists(file))
                return set;

            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                if (IsSha256Hex(line))
                    set.Add(line.ToLowerInvariant());
            }
        }
        catch
        {
            /* 白名单不可读按空处理，不阻断启动或激活流程 */
        }

        return set;
    }

    /// <summary>
    /// 完整校验：Trim → 格式校验（MCL- 前缀 + Base64）→ SHA-256 → 白名单查找。
    /// 命中时返回激活码哈希（供 DPAPI 加密后写入 sponsorHash），未命中返回 false。
    /// </summary>
    public static bool TryValidate(string? code, out string hash)
    {
        hash = string.Empty;

        var trimmed = (code ?? string.Empty).Trim();
        if (!IsFormatValid(trimmed))
            return false;

        var h = HashCode(trimmed);
        if (!LoadHashes().Contains(h))
            return false;

        hash = h;
        return true;
    }

    private static bool IsSha256Hex(string s)
    {
        if (s.Length != 64)
            return false;

        foreach (var ch in s)
        {
            if (!Uri.IsHexDigit(ch))
                return false;
        }

        return true;
    }
}
