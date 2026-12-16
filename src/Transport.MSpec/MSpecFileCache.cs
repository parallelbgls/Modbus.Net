using System.Collections.Concurrent;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec
{

    /// <summary>
    /// mspec 文件解析缓存——按 key（文件路径或自定义键）缓存已解析的 <see cref="MSpecFile"/>，
    /// 避免重复解析同一 mspec（进程级静态缓存，线程安全）。
    /// </summary>
    public class MSpecFileCache
    {
        private static readonly ConcurrentDictionary<string, MSpecFile> Cache = new();

        /// <summary>按文件路径取缓存，缺失则读取并解析该文件。</summary>
        public static MSpecFile GetOrParse(string filePath)
        {
            return Cache.GetOrAdd(filePath, path =>
            {
                string content = File.ReadAllText(path);
                MSpecParser parser = new MSpecParser();
                return parser.Parse(content);
            });
        }

        /// <summary>按自定义 key 缓存 mspec 文本解析结果（key 已存在则直接返回缓存）。</summary>
        public static MSpecFile ParseAndCache(string key, string content)
        {
            return Cache.GetOrAdd(key, _ =>
            {
                MSpecParser parser = new MSpecParser();
                return parser.Parse(content);
            });
        }

        /// <summary>移除指定 key 的缓存条目。</summary>
        public static void Invalidate(string key)
        {
            Cache.TryRemove(key, out _);
        }

        /// <summary>清空全部缓存（测试隔离用）。</summary>
        public static void Clear()
        {
            Cache.Clear();
        }
    }
}
