using System;
using System.Collections.Generic;
using Transport.MSpec.Ast;

namespace Transport.MSpec.Parser
{
    /// <summary>
    ///     一份「跨语料同名类型」记录：首次出现者 + 后出现的同名定义 + 两者是否同构。
    /// </summary>
    public sealed class MSpecCorpusTypeDuplicate
    {
        /// <summary>先出现的那份定义（合并时保留的那一份）。</summary>
        public ComplexTypeDefinition Kept { get; set; } = null!;

        /// <summary>先出现那份所在的语料路径。</summary>
        public string KeptPath { get; set; } = "";

        /// <summary>后出现的同名定义。</summary>
        public ComplexTypeDefinition Duplicate { get; set; } = null!;

        /// <summary>后出现那份所在的语料路径。</summary>
        public string DuplicatePath { get; set; } = "";

        /// <summary>两份定义是否**逐属性同构**（<c>true</c> = 可合并为一份；<c>false</c> = 必须报错）。</summary>
        public bool IsEquivalent { get; set; }
    }

    /// <summary>
    ///     多语料合并前的同名类型盘点（编译式通道与强类型通道共用）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         「同名」本身不是错误，**同名不同构**才是：两份逐字段同构的定义合并后只剩一种语法，
    ///     语义上没有可错之处（上游把同一公共头类型在多份 <c>.mspec</c> 里各抄一份是常见形态）；
    ///     而语法不同的同名类型一旦合并，就会让某个家族悄悄用错语法。
    ///     </para>
    ///     <para>
    ///         判定只看结构（<see cref="MSpecTypeShapeComparer" />），与文件名、解析顺序无关 ——
    ///         「先解析者胜」只在两者同构时才被允许，因为此时没有第二种语法可胜。
    ///     </para>
    /// </remarks>
    public static class MSpecCorpusTypeDuplicates
    {
        /// <summary>
        ///     盘点全部语料之间的同名顶层类型。
        /// </summary>
        /// <param name="corpora">按**合并顺序**给出的语料（路径 + 已解析 AST）</param>
        /// <returns>每一条「后出现的同名定义」及其判定；无同名时返回空表</returns>
        public static IReadOnlyList<MSpecCorpusTypeDuplicate> Scan(
            IReadOnlyList<(string Path, MSpecFile File)> corpora)
        {
            if (corpora is null)
            {
                throw new ArgumentNullException(nameof(corpora));
            }

            List<MSpecCorpusTypeDuplicate> duplicates = new();
            Dictionary<string, (ComplexTypeDefinition Definition, string Path)> seen =
                new(StringComparer.Ordinal);

            foreach ((string path, MSpecFile file) in corpora)
            {
                foreach (ComplexTypeDefinition definition in file.Types)
                {
                    if (seen.TryGetValue(definition.Name, out (ComplexTypeDefinition Definition, string Path) first))
                    {
                        duplicates.Add(new MSpecCorpusTypeDuplicate
                        {
                            Kept = first.Definition,
                            KeptPath = first.Path,
                            Duplicate = definition,
                            DuplicatePath = path,
                            IsEquivalent = MSpecTypeShapeComparer.AreEquivalent(first.Definition, definition),
                        });
                        continue;
                    }

                    seen[definition.Name] = (definition, path);
                }
            }

            return duplicates;
        }
    }
}
