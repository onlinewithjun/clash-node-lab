using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace ClashNodeLabDesktop
{
    public sealed class ApiState
    {
        public string session { get; set; }
        public LiveInfo live { get; set; }
        public List<NodeInfo> nodes { get; set; }
        public BatchInfo run { get; set; }
        public List<BatchInfo> history { get; set; }
        public SettingsInfo settings { get; set; }
        public RolloutInfo rollout { get; set; }
        public CapabilitiesInfo capabilities { get; set; }
    }

    public sealed class LiveInfo
    {
        public string mode { get; set; }
        public bool? tun { get; set; }
        public string @interface { get; set; }
        public string error { get; set; }
        public bool? switchesEnabled { get; set; }
        public string switchReason { get; set; }
        public List<GroupInfo> groups { get; set; }
    }

    public sealed class GroupInfo
    {
        public string name { get; set; }
        public string selected { get; set; }
        public List<GroupMemberInfo> members { get; set; }
    }

    public sealed class GroupMemberInfo
    {
        public string id { get; set; }
        public string name { get; set; }
    }

    public sealed class SettingsInfo
    {
        public bool? auto { get; set; }
    }

    public sealed class RolloutInfo
    {
        public bool ready { get; set; }
        public string reason { get; set; }
    }

    public sealed class CapabilitiesInfo
    {
        public bool? fullScan { get; set; }
        public bool? regionScan { get; set; }
        public int? defaultTopK { get; set; }
    }

    public sealed class NodeInfo
    {
        public string id { get; set; }
        public string name { get; set; }
        public string region { get; set; }
        public string type { get; set; }
        public bool current { get; set; }
    }

    public sealed class BatchInfo
    {
        public string id { get; set; }
        public string mode { get; set; }
        public string purpose { get; set; }
        public string status { get; set; }
        public string phase { get; set; }
        public int? completed { get; set; }
        public int? total { get; set; }
        public object bytes { get; set; }
        public int? topK { get; set; }
        public List<string> regions { get; set; }
        public object siteProgress { get; set; }
        public object downloadProgress { get; set; }
        public string error { get; set; }
        public object time { get; set; }
        public List<RowInfo> results { get; set; }
        public List<RankingInfo> rankings { get; set; }
    }

    public sealed class RowInfo
    {
        public string id { get; set; }
        public string name { get; set; }
        public string region { get; set; }
        public HealthInfo health { get; set; }
        public DownloadInfo download { get; set; }
        public SitesInfo sites { get; set; }
        public ExitInfo exit { get; set; }
        public string skip { get; set; }
        public string error { get; set; }
    }

    public sealed class HealthInfo
    {
        public double? p50 { get; set; }
        public double? jitter { get; set; }
        public int? ok { get; set; }
        public int? total { get; set; }
    }

    public sealed class DownloadInfo
    {
        public double? mbps { get; set; }
        public int? ok { get; set; }
        public int? total { get; set; }
    }

    public sealed class SitesInfo
    {
        public SiteInfo chatgpt { get; set; }
        public SiteInfo codex { get; set; }
        public SiteInfo antigravity { get; set; }
        public SiteInfo google { get; set; }
    }

    public sealed class SiteInfo
    {
        public double? p50 { get; set; }
        public int? ok { get; set; }
        public int? total { get; set; }
        public string status { get; set; }
    }

    public sealed class ExitInfo
    {
        public bool? verified { get; set; }
        public string region { get; set; }
        public string reason { get; set; }
    }

    public sealed class RankingInfo
    {
        public string purpose { get; set; }
        public List<RankEntry> entries { get; set; }
    }

    public sealed class RankEntry
    {
        public string nodeId { get; set; }
        public string name { get; set; }
        public string region { get; set; }
        public RankMetric metric { get; set; }
    }

    public sealed class RankMetric
    {
        public double? score { get; set; }
        public double? coverage { get; set; }
        public double? p50 { get; set; }
        public double? mbps { get; set; }
        public int? ok { get; set; }
        public int? total { get; set; }
        public string status { get; set; }
    }

    internal enum SemanticTone
    {
        Neutral,
        Success,
        Warning,
        Challenge,
        Error,
        Info
    }

    internal sealed class BadgeSpec
    {
        public string Text;
        public string Tooltip;
        public SemanticTone Tone;
        public bool ShowDot;

        public BadgeSpec(string text, SemanticTone tone, string tooltip, bool showDot)
        {
            Text = text;
            Tone = tone;
            Tooltip = tooltip;
            ShowDot = showDot;
        }
    }

    internal sealed class PurposeOption
    {
        public readonly string Value;
        public readonly string Label;

        public PurposeOption(string value, string label)
        {
            Value = value;
            Label = label;
        }

        public override string ToString()
        {
            return Label;
        }
    }

    internal sealed class RegionBucket
    {
        public string Code;
        public string Label;
        public int Count;
    }

    internal sealed class RowView
    {
        public string Id;
        public string Name;
        public string Region;
        public string Type;
        public bool IsCurrent;
        public RowInfo Result;
        public BatchInfo Batch;
        public int RankIndex;
    }

    internal sealed class StateFetchResult
    {
        public string Json;
        public string Error;
    }

    internal sealed class ApiPostResult
    {
        public bool Ok;
        public string Error;
    }

    internal static class LabFormat
    {
        public static string NormalizeStatus(string status)
        {
            return string.IsNullOrWhiteSpace(status) ? string.Empty : status.Trim().ToLowerInvariant();
        }

        public static string NormalizeRegion(string region)
        {
            string normalized = string.IsNullOrWhiteSpace(region) ? string.Empty : region.Trim().ToUpperInvariant();
            return normalized.Length == 0 ? "UNKNOWN" : normalized;
        }

        public static string RegionChineseName(string code)
        {
            string c = NormalizeRegion(code);
            if (c == "JP") return "日本";
            if (c == "TW") return "台湾";
            if (c == "SG") return "新加坡";
            if (c == "US") return "美国";
            if (c == "KR") return "韩国";
            if (c == "GB" || c == "UK") return "英国";
            if (c == "DE") return "德国";
            if (c == "FR") return "法国";
            if (c == "CA") return "加拿大";
            if (c == "AU") return "澳大利亚";
            if (c == "NL") return "荷兰";
            if (c == "OTHER") return "其他地区";
            if (c == "UNKNOWN") return "未知";
            return c;
        }

        public static string RegionFullLabel(string code)
        {
            string c = NormalizeRegion(code);
            string cn = RegionChineseName(c);
            return cn == c ? c : cn + " " + c;
        }

        public static string RegionShortLabel(string code)
        {
            string c = NormalizeRegion(code);
            if (c == "OTHER") return "其他";
            if (c == "UNKNOWN") return "未知";
            return c;
        }

        public static string PurposeLabel(string purpose)
        {
            string p = NormalizeStatus(purpose);
            if (p == "overall") return "综合";
            if (p == "chatgpt") return "ChatGPT";
            if (p == "codex") return "Codex";
            if (p == "antigravity") return "Antigravity";
            if (p == "google") return "Google";
            if (p == "download") return "下载";
            return string.IsNullOrEmpty(purpose) ? "—" : purpose;
        }

        public static string ScopeLabel(BatchInfo batch)
        {
            if (batch == null) return "全地区";
            if (batch.regions != null && batch.regions.Count > 0)
            {
                string first = RegionChineseName(batch.regions[0]);
                if (batch.regions.Count == 1) return "按地区 · " + first;
                return "按地区 · " + first + " +" + (batch.regions.Count - 1).ToString(CultureInfo.InvariantCulture);
            }

            string m = NormalizeStatus(batch.mode);
            if (m == "all") return "全地区";
            if (m == "region") return "按地区";
            if (m == "quick") return "快速测速";
            if (m == "deep") return "定向深测";
            return string.IsNullOrEmpty(batch.mode) ? "全地区" : batch.mode;
        }

        public static string BatchStatusLabel(string status)
        {
            string s = NormalizeStatus(status);
            if (s == "running") return "测速中";
            if (s == "stopping") return "正在停止";
            if (s == "done") return "已完成";
            if (s == "partial") return "部分完成";
            if (s == "cancelled") return "已取消";
            if (s == "error") return "出错";
            return "历史";
        }

        public static string PhaseLabel(string phase)
        {
            string p = NormalizeStatus(phase);
            if (p == "screen") return "阶段 1/3 · 节点初筛";
            if (p == "sites") return "阶段 2/3 · 站点复测";
            if (p == "download") return "阶段 3/3 · 下载测速";
            return "准备测速中";
        }

        public static string FormatLatency(double? value)
        {
            return value.HasValue ? value.Value.ToString("0", CultureInfo.InvariantCulture) + " ms" : "—";
        }

        public static string FormatMbps(double? value)
        {
            return value.HasValue ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps" : "—";
        }

        public static string FormatBytes(double bytes)
        {
            string[] units = new string[] { "B", "KB", "MB", "GB" };
            double v = Math.Max(0.0, bytes);
            int u = 0;
            while (v >= 1024.0 && u < units.Length - 1)
            {
                v /= 1024.0;
                u++;
            }
            return v.ToString(u == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[u];
        }

        public static string FormatBatchTime(object value)
        {
            string stamp = value as string;
            DateTimeOffset recordedAt;
            if (!string.IsNullOrWhiteSpace(stamp)
                && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out recordedAt))
            {
                return recordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
            return "—";
        }

        public static bool IsSiteReachable(SiteInfo site)
        {
            if (site == null) return false;
            string s = NormalizeStatus(site.status);
            return s == "pass" || s == "auth_required" || s == "websocket";
        }

        public static BadgeSpec SiteBadge(string siteLabel, SiteInfo site)
        {
            if (site == null || (site.total.GetValueOrDefault() <= 0 && string.IsNullOrEmpty(site.status)))
            {
                return new BadgeSpec("—", SemanticTone.Neutral, siteLabel + "：本批次未测", false);
            }

            string s = NormalizeStatus(site.status);
            string ms = site.p50.HasValue ? site.p50.Value.ToString("0", CultureInfo.InvariantCulture) + "ms" : "可达";

            if (s == "pass")
            {
                return new BadgeSpec(ms, SemanticTone.Success, siteLabel + " 接口可达（" + ms + "），匿名探测正常", true);
            }

            if (s == "auth_required")
            {
                return new BadgeSpec(
                    ms,
                    SemanticTone.Success,
                    siteLabel + " 后端接口可达（" + ms + "）：匿名探测返回认证提示（HTTP 401/405），属正常连通状态，未触发地区拦截或风控，无需验证码。",
                    true);
            }

            if (s == "websocket")
            {
                return new BadgeSpec(ms, SemanticTone.Success, siteLabel + " WebSocket 握手成功（" + ms + "），接口连通正常", true);
            }

            if (s == "challenge")
            {
                return new BadgeSpec("风控挑战", SemanticTone.Challenge, siteLabel + " 返回人机验证/风控页，当前出口 IP 可能受限", true);
            }

            if (s == "http_403")
            {
                return new BadgeSpec("403 拒绝", SemanticTone.Error, siteLabel + " 返回 HTTP 403，出口地区或 IP 可能被封锁", true);
            }

            if (s == "http_429")
            {
                return new BadgeSpec("429 限流", SemanticTone.Warning, siteLabel + " 请求触发限流（HTTP 429），稍后重测通常可恢复", true);
            }

            if (s == "timeout")
            {
                return new BadgeSpec("超时", SemanticTone.Error, siteLabel + " 探测超时，节点响应过慢", true);
            }

            if (s == "connection" || s == "proxy_connect" || s == "tls")
            {
                return new BadgeSpec("连接失败", SemanticTone.Error, siteLabel + " 无法建立连接（" + s + "）", true);
            }

            if (site.p50.HasValue)
            {
                return new BadgeSpec(ms, SemanticTone.Neutral, siteLabel + " · " + site.status, false);
            }

            return new BadgeSpec(string.IsNullOrEmpty(site.status) ? "失败" : site.status, SemanticTone.Error, siteLabel + " · " + site.status, false);
        }

        public static BadgeSpec ExitBadge(ExitInfo exit)
        {
            if (exit == null)
            {
                return new BadgeSpec("未测", SemanticTone.Neutral, "尚未执行出口核验", false);
            }

            if (exit.verified.HasValue && exit.verified.Value)
            {
                string reg = string.IsNullOrWhiteSpace(exit.region) ? "已验证" : RegionShortLabel(exit.region);
                return new BadgeSpec(
                    "已核验 " + reg,
                    SemanticTone.Success,
                    "出口已核验：" + (string.IsNullOrWhiteSpace(exit.region) ? "未知" : RegionFullLabel(exit.region)) + "\r\n" + (exit.reason ?? string.Empty),
                    true);
            }

            if (!string.IsNullOrWhiteSpace(exit.region))
            {
                string reg = RegionShortLabel(exit.region);
                return new BadgeSpec(
                    "出口待核对 " + reg,
                    SemanticTone.Info,
                    "已获得出口地区（" + RegionFullLabel(exit.region) + "），但未能通过本机物理网卡套接字核对，不代表节点离线。\r\n原因：" + (exit.reason ?? "网卡套接字未匹配"),
                    true);
            }

            return new BadgeSpec(
                "出口离线",
                SemanticTone.Error,
                "无法连通出口探测服务，节点可能离线或超时。\r\n原因：" + (exit.reason ?? "连接失败"),
                true);
        }

        public static BadgeSpec RowStatusBadge(RowView view)
        {
            RowInfo row = view == null ? null : view.Result;
            if (row == null)
            {
                bool running = view != null && view.Batch != null && IsBatchRunning(view.Batch);
                return new BadgeSpec(running ? "待测" : "未测", SemanticTone.Neutral, running ? "排队等待测速" : "尚无测速记录", false);
            }

            string skip = NormalizeStatus(row.skip);
            bool exitVerified = row.exit != null && row.exit.verified.HasValue && row.exit.verified.Value;
            bool exitHasRegion = row.exit != null && !string.IsNullOrWhiteSpace(row.exit.region);

            if (skip == "excluded")
            {
                return new BadgeSpec("已排除", SemanticTone.Neutral, row.exit != null && !string.IsNullOrEmpty(row.exit.reason) ? row.exit.reason : "香港出口已自动排除", false);
            }

            if (skip == "exit_unverified" || !exitVerified)
            {
                if (exitHasRegion)
                {
                    return new BadgeSpec(
                        "待核对",
                        SemanticTone.Info,
                        "已返回出口地区 " + RegionFullLabel(row.exit.region) + "，但网卡核对未确认。\r\n原因：" + (row.exit.reason ?? "—"),
                        true);
                }

                return new BadgeSpec(
                    "离线",
                    SemanticTone.Error,
                    "无法连通出口探测服务。\r\n原因：" + (row.exit != null ? (row.exit.reason ?? "连接失败") : "连接失败"),
                    true);
            }

            if (skip == "health_unavailable" || skip == "probe_error")
            {
                return new BadgeSpec("不可用", SemanticTone.Error, !string.IsNullOrEmpty(row.error) ? row.error : "基础健康探测全部失败", true);
            }

            if (skip == "high_latency")
            {
                return new BadgeSpec("高延迟", SemanticTone.Warning, "延迟超过 1500 ms 阈值，已跳过站点与下载复测", true);
            }

            if (skip == "not_shortlisted")
            {
                return new BadgeSpec("已初筛", SemanticTone.Neutral, "初筛通过，未进入 Top K 复测名单", false);
            }

            SiteInfo[] siteList = row.sites == null
                ? new SiteInfo[0]
                : new SiteInfo[] { row.sites.chatgpt, row.sites.codex, row.sites.antigravity, row.sites.google };
            int measured = 0;
            int reachable = 0;
            foreach (SiteInfo s in siteList)
            {
                if (s != null && (s.total.GetValueOrDefault() > 0 || !string.IsNullOrEmpty(s.status)))
                {
                    measured++;
                    if (IsSiteReachable(s)) reachable++;
                }
            }

            if (measured > 0)
            {
                if (reachable == measured)
                {
                    return new BadgeSpec("可用", SemanticTone.Success, "全部已测站点均可正常连通（含匿名探测返回 401 的后端可达状态）", true);
                }
                if (reachable > 0)
                {
                    return new BadgeSpec("部分受限", SemanticTone.Warning, reachable.ToString(CultureInfo.InvariantCulture) + "/" + measured.ToString(CultureInfo.InvariantCulture) + " 个站点可达，部分站点受风控或超时影响", true);
                }
                return new BadgeSpec("不可用", SemanticTone.Error, "已测站点均未能连通", true);
            }

            return new BadgeSpec("已初筛", SemanticTone.Success, "基础健康探测通过", true);
        }

        public static bool IsRowUsable(RowView view)
        {
            BadgeSpec badge = RowStatusBadge(view);
            return badge.Text == "可用" || badge.Text == "部分受限" || badge.Text == "已初筛" || badge.Text == "待核对";
        }

        public static bool IsBatchRunning(BatchInfo batch)
        {
            if (batch == null) return false;
            string s = NormalizeStatus(batch.status);
            return s == "running" || s == "stopping";
        }

        public static int CountUsable(BatchInfo batch)
        {
            if (batch == null || batch.results == null) return 0;
            int count = 0;
            foreach (RowInfo row in batch.results)
            {
                RowView v = new RowView { Result = row, Batch = batch };
                BadgeSpec b = RowStatusBadge(v);
                if (b.Text == "可用" || b.Text == "部分受限" || b.Text == "已初筛")
                {
                    count++;
                }
            }
            return count;
        }

        public static double? ReadNumber(object value)
        {
            if (value == null) return null;
            if (value is double) return (double)value;
            if (value is float) return (float)value;
            if (value is decimal) return (double)(decimal)value;
            if (value is long) return (long)value;
            if (value is int) return (int)value;
            double parsed;
            if (double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return null;
        }

        public static int? ReadObjectInt(object container, string propertyName)
        {
            Dictionary<string, object> dict = container as Dictionary<string, object>;
            if (dict == null) return null;
            foreach (KeyValuePair<string, object> pair in dict)
            {
                if (string.Equals(pair.Key, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    double? v = ReadNumber(pair.Value);
                    return v.HasValue ? (int?)Convert.ToInt32(v.Value) : null;
                }
            }
            return null;
        }

        public static string FirstNonEmpty(params string[] values)
        {
            if (values == null) return string.Empty;
            foreach (string v in values)
            {
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return string.Empty;
        }
    }
}
