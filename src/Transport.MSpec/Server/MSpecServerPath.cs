using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Transport.MSpec.Ast;

namespace Transport.MSpec.Server
{
    /// <summary>
    ///     服务端声明面的**字段路径**：<c>path := seg ( '.' seg )*</c>，<c>seg := NAME | NAME '[' INT ']'</c>，
    ///     根保留字 <c>_type</c> 表示本层 <c>typeSwitch</c> 的 case 名。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 为什么必须做 **AST 逐段校验**（不是「字符串能解析就放行」）：路径是语料字段名的**第二事实源**。
    ///         字段改名 / 层级改动不会让构建失败，运行期取不到值就退化成「命令码为空 → 全部命令被拒」——
    ///         线上表现为「所有命令都不支持」，而构建 0 告警（同一类缺陷）。
    ///     </para>
    ///     <para>
    ///         本文件里的 <c>switch</c> 只按 **AST 节点类型 / 值种类** 分派，不含任何命令码分派
    ///         （<c>GenericServerCriteriaLockTests.Criterion2</c> 的扫描面是三个既有文件，本文件不在其中，
    ///         也不应被扩进去：那条判据针对的是「按命令码 switch」）。
    ///     </para>
    ///     <para>
    ///         **不做**：范围切片 <c>v[1..4]</c>、位切片、通配/遍历、路径里的算术与函数调用
    ///         —— 否则声明面会长出第二套表达式语言。
    ///     </para>
    /// </remarks>
    public sealed class MSpecServerPath
    {
        /// <summary>case 名段的保留字（解码树里的 <c>_type</c>）。</summary>
        public const string CaseNameSegment = "_type";

        /// <summary>
        ///     复合判别声明的**路径分隔符**（<c>commandPath "command;response;packetLength"</c>）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         用 <c>;</c> 而不是新增 <c>commandPaths</c> 字段：单路径声明（<c>"pdu.functionFlag"</c>）在同一字段里
        ///         继续成立，语料不必区分「单段命令」与「复合命令」两种形态；两套字段会让「身份从哪来」有两个答案
        ///         （与 <c>commandPath</c> / <c>commandCasePath</c> 互斥同一条理由）。
        ///     </para>
        ///     <para>
        ///         分隔符与段文法不冲突：段名只允许字母/下划线/数字，下标只允许十进制整数，两者都装不下 <c>;</c>。
        ///         所以「按 <c>;</c> 切开、每段仍按单路径文法解析」是**封闭文法的自然扩展**，不是第二套表达式语言。
        ///     </para>
        /// </remarks>
        public const char PathListSeparator = ';';

        /// <summary>
        ///     命令映射表里**复合键各段之间的分隔符**（<c>commandMap "4,true,0=..."</c>）。
        /// </summary>
        /// <remarks>
        ///     与 <see cref="PathListSeparator"/> 分开是刻意的：前者分隔「声明了几条路径」，后者分隔「键里有几段」。
        ///     两者在复合判别语料上并不相等 —— <c>commandPath</c> 三条路径、<c>typeSwitch</c> 的多数 case 只给前两段
        ///     （<c>['0x0001','false' …]</c>），键就是 <c>"1,false"</c>。见 <see cref="BuildKey"/> 的前缀口径。
        /// </remarks>
        public const char KeySegmentSeparator = ',';

        private MSpecServerPath(string text, IReadOnlyList<MSpecServerPathSegment> segments)
        {
            Text = text;
            Segments = segments;
        }

        /// <summary>路径原文（错误信息与诊断用）。</summary>
        public string Text { get; }

        /// <summary>逐段解析结果。</summary>
        public IReadOnlyList<MSpecServerPathSegment> Segments { get; }

        /// <summary>
        ///     解析路径文本（只做文法，不碰 AST）。文法错误抛 <see cref="MSpecServerPathException"/>。
        /// </summary>
        /// <param name="text">路径原文（语料 <c>[const string]</c> 的取值）。</param>
        /// <returns>解析结果。</returns>
        public static MSpecServerPath Parse(string? text)
        {
            if (text is null)
            {
                throw new MSpecServerPathException("路径为空（应为 name 或 name.name 形态）。");
            }

            string trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                throw new MSpecServerPathException("路径为空（应为 name 或 name.name 形态）。");
            }
            string[] pieces = trimmed.Split('.');
            List<MSpecServerPathSegment> segments = [];
            for (int i = 0; i < pieces.Length; i++)
            {
                segments.Add(ParseSegment(trimmed, i, pieces[i]));
            }

            return new MSpecServerPath(trimmed, segments);
        }

        /// <summary>
        ///     解析**多路径**声明（复合判别键）：<c>commandPath "command;response;packetLength"</c>。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         单路径是它的 1 元素特例，所以调用方只有一条路径形态要走：<c>ParseMany("pdu.functionFlag")</c>
        ///         得到一条路径，与 <see cref="Parse"/> 逐字段等价。
        ///     </para>
        ///     <para>
        ///         🔴 重复路径是**声明错误**：同一条路径取两次值会让复合键里出现两个相同段，那条键永远命中不到，
        ///         而构建期 0 告警。失败形态太安静，所以在这里就拦。
        ///     </para>
        /// </remarks>
        /// <param name="text">路径清单原文（<c>;</c> 分隔）。</param>
        /// <returns>按声明顺序的路径清单（至少一条）。</returns>
        public static IReadOnlyList<MSpecServerPath> ParseMany(string? text)
        {
            if (text is null)
            {
                throw new MSpecServerPathException(
                    "路径为空（应为 name 或 name.name 形态；多条路径用 '" + PathListSeparator + "' 分隔）。");
            }

            string trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                throw new MSpecServerPathException(
                    "路径为空（应为 name 或 name.name 形态；多条路径用 '" + PathListSeparator + "' 分隔）。");
            }

            List<MSpecServerPath> paths = [];
            string[] pieces = trimmed.Split(PathListSeparator);
            for (int i = 0; i < pieces.Length; i++)
            {
                string piece = pieces[i].Trim();
                if (piece.Length == 0)
                {
                    throw new MSpecServerPathException(
                        "路径清单 '" + trimmed + "' 的第 " + Position(i) + " 条路径为空（多余的 '" + PathListSeparator + "'）。");
                }

                MSpecServerPath path = Parse(piece);
                foreach (MSpecServerPath existing in paths)
                {
                    if (string.Equals(existing.Text, path.Text, StringComparison.Ordinal))
                    {
                        throw new MSpecServerPathException(
                            "路径清单 '" + trimmed + "' 重复声明了路径 '" + path.Text
                            + "'（同一条路径取两次值，复合键永远命中不到）。");
                    }
                }

                paths.Add(path);
            }

            return paths;
        }

        /// <summary>
        ///     把复合判别键的前 <paramref name="count"/> 段拼成命令映射表的键（<c>"4,true,0"</c>）。
        /// </summary>
        /// <param name="segments">已归一的段值（见 <see cref="TryResolveSegments"/>）。</param>
        /// <param name="count">取前几段（前缀匹配用；1 ≤ count ≤ 段数）。</param>
        /// <returns>映射表键文本。</returns>
        public static string BuildKey(IReadOnlyList<string> segments, int count)
        {
            if (segments is null)
            {
                throw new ArgumentNullException(nameof(segments));
            }

            if (count <= 0 || count > segments.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count,
                    "前缀段数必须落在 1.." + segments.Count.ToString(CultureInfo.InvariantCulture) + " 之间。");
            }

            StringBuilder builder = new();
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    builder.Append(KeySegmentSeparator);
                }

                builder.Append(segments[i]);
            }

            return builder.ToString();
        }

        /// <summary>
        ///     按 N 条路径从**解码树**取值，得到复合判别键的各段（已归一为命令码文本）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         🔴 取值顺序是「解码树优先、判别参数兜底」：判别参数（<c>[discriminatedType X (bit response)]</c>
        ///         的 <c>response</c>）**不上线**，解码树里根本没有这个键，而它正是请求/应答区分的唯一判据。
        ///         兜底只对**单段**路径、且名字确实是声明面的类型参数时生效 —— 构建期已用 AST 校验过「这条路径终点
        ///         是根类型的判别参数」（<see cref="MSpecServerPathTarget.IsRootParameter"/>），所以这里不是猜。
        ///         线上字段与参数同名时线上值赢（先试解码树）。
        ///     </para>
        ///     <para>
        ///         任一段取不到 / 解出空值都**不**退化成短前缀：短前缀是「声明面上就是那么短的键」，不是
        ///         「这一帧缺了一段」。混淆两者会让畸形帧静默命中通用分支。
        ///     </para>
        /// </remarks>
        /// <param name="tree">根解码结果。</param>
        /// <param name="paths">已解析的路径清单（≥1 条）。</param>
        /// <param name="parameters">声明面的根类型判别参数（可空；空 ⇒ 只认解码树）。</param>
        /// <param name="segments">取到的各段（成功时长度 = 路径数）。</param>
        /// <param name="empty">失败原因是否为「取到了但为空值」。</param>
        /// <param name="error">失败时的可点名错误。</param>
        /// <returns>是否全部取到。</returns>
        public static bool TryResolveSegments(
            IReadOnlyDictionary<string, object?> tree,
            IReadOnlyList<MSpecServerPath> paths,
            IReadOnlyDictionary<string, object>? parameters,
            out string[] segments,
            out bool empty,
            out string? error)
        {
            if (tree is null)
            {
                throw new ArgumentNullException(nameof(tree));
            }

            if (paths is null || paths.Count == 0)
            {
                throw new ArgumentException("路径清单至少要有 1 条。", nameof(paths));
            }

            segments = new string[paths.Count];
            empty = false;
            error = null;
            for (int i = 0; i < paths.Count; i++)
            {
                MSpecServerPath path = paths[i];
                string prefix = paths.Count == 1
                    ? "路径 '" + path.Text + "'"
                    : "第 " + Position(i) + " 条路径 '" + path.Text + "'";

                bool resolved = TryResolveValue(tree, path, out object? value, out string? treeError) && value is not null;
                if (!resolved
                    && path.Segments.Count == 1
                    && path.Segments[0].Index is null
                    && parameters is not null
                    && parameters.TryGetValue(path.Segments[0].Name, out object? parameterValue))
                {
                    value = parameterValue;
                    resolved = true;
                    treeError = null;
                }

                if (!resolved)
                {
                    error = prefix + " 取不到：" + (treeError ?? "解码树里该路径解出 null。");
                    return false;
                }

                string? textValue = NormalizeValue(value);
                if (string.IsNullOrEmpty(textValue))
                {
                    empty = true;
                    error = prefix + " 解出空值（解码树/判别参数给的是 null 或空文本）。";
                    return false;
                }

                segments[i] = MSpecServerDeclaration.NormalizeCommandCode(textValue);
            }

            return true;
        }

        /// <summary>
        ///     逐段走 AST：确认每一段在语料里真实存在，并给出终点的值域（命令映射表校验的判据）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语义与解码树对齐：<c>typeSwitch</c> 的 case 字段被**平铺**到同一个字典里（引擎/编译式同口径），
        ///         所以同一层的成员 = 类型自身字段 ∪ 其 <c>typeSwitch</c> 各 case 的字段（含嵌套 switch）。
        ///         同一层多个 case 都有同名成员且类型不同时，逐分支求值、**任一分支持续成立即可**
        ///         （例如 <c>parameter.items[0].address.byteAddress</c>：<c>items</c> 的
        ///         两个 case 元素类型不同，只有其中一条分支持续到 <c>address</c>）。
        ///     </para>
        ///     <para>
        ///         <c>dataIo</c> 类型不可穿越（成员在 case 里、由外部数据点驱动）；数组段必须带下标才可继续；
        ///         标量/枚举之后不得再有段。
        ///     </para>
        /// </remarks>
        /// <param name="types">合并后语料的类型全集（键 = 类型名）。</param>
        /// <param name="root">路径起点类型（封套请求/响应根）。</param>
        /// <param name="error">失败时的可点名错误（成功为 <c>null</c>）。</param>
        /// <param name="allowArrayTerminal">
        ///     是否允许**止于数组字段本体**（<c>pdu.value</c> 不带下标）。应答模板的 <c>$data</c> 与
        ///     <c>outputPath</c> 要的就是「把一组值整个落到这个数组字段」，其余调用方仍按
        ///     「数组不是标量」拒绝（既有口径不变）。
        /// </param>
        /// <returns>终点描述；失败返回 <c>null</c>。</returns>
        public MSpecServerPathTarget? Validate(
            IReadOnlyDictionary<string, ComplexTypeDefinition> types,
            ComplexTypeDefinition root,
            out string? error,
            bool allowArrayTerminal = false,
            IReadOnlyList<Argument>? rootParameters = null)
        {
            if (types is null)
            {
                throw new ArgumentNullException(nameof(types));
            }

            if (root is null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            error = null;
            if (root is not (TypeDefinition or DiscriminatedTypeDefinition))
            {
                error = "路径 '" + Text + "' 的起点类型 '" + root.Name + "' 是" + DescribeKind(root)
                    + "，不能作为路径根（只支持普通类型与判别类型）。";
                return null;
            }

            List<ComplexTypeDefinition> current = [root];
            for (int i = 0; i < Segments.Count; i++)
            {
                MSpecServerPathSegment segment = Segments[i];
                bool isLast = i == Segments.Count - 1;

                if (string.Equals(segment.Name, CaseNameSegment, StringComparison.Ordinal))
                {
                    string? caseError = ResolveCaseName(segment, isLast, i, current, out MSpecServerPathTarget? caseTarget);
                    if (caseError is not null)
                    {
                        error = caseError;
                        return null;
                    }

                    return caseTarget;
                }

                List<MemberCandidate> candidates = [];
                List<string> available = [];
                foreach (ComplexTypeDefinition type in current)
                {
                    foreach (FieldDefinition field in LevelFields(type))
                    {
                        string? name = FieldName(field);
                        if (name is null)
                        {
                            continue;
                        }

                        if (!available.Contains(name, StringComparer.Ordinal))
                        {
                            available.Add(name);
                        }

                        if (string.Equals(name, segment.Name, StringComparison.Ordinal))
                        {
                            candidates.Add(new MemberCandidate(field, type));
                        }
                    }
                }

                if (candidates.Count == 0)
                {
                    // 根类型的判别参数（`[discriminatedType X (bit response)]` 的 response）：
                    // 它**不上线**，解码树里没有这个键，但它是声明的静态事实 —— 复合判别的第二/第三段正是参数
                    // （如 command,response,packetLength）。只在「成员确实不存在」时才回落到参数，成员优先。
                    if (i == 0 && rootParameters is not null)
                    {
                        MSpecServerPathTarget? parameterTarget = ResolveRootParameter(
                            rootParameters, segment, i, isLast, root, out string? parameterError);
                        if (parameterTarget is not null)
                        {
                            return parameterTarget;
                        }

                        if (parameterError is not null)
                        {
                            error = parameterError;
                            return null;
                        }

                        foreach (Argument argument in rootParameters)
                        {
                            string label = argument.Name + "（判别参数）";
                            if (!available.Contains(label, StringComparer.Ordinal))
                            {
                                available.Add(label);
                            }
                        }
                    }

                    error = "路径 '" + Text + "' 的第 " + Position(i) + " 段 '" + segment
                        + "' 不存在：类型 " + DescribeTypes(current) + " 里没有该成员（可用："
                        + (available.Count == 0 ? "（无）" : string.Join(", ", available)) + "）。";
                    return null;
                }

                List<ComplexTypeDefinition> next = [];
                MSpecServerPathTarget? terminal = null;
                List<string> branchErrors = [];
                foreach (MemberCandidate candidate in candidates)
                {
                    MSpecServerPathTarget? branchTarget = ResolveMember(
                        candidate, segment, i, isLast, types, next, branchErrors, allowArrayTerminal);
                    if (branchTarget is not null)
                    {
                        terminal = terminal is null ? branchTarget : MergeTargets(terminal, branchTarget);
                    }
                }

                if (isLast)
                {
                    if (terminal is not null)
                    {
                        return terminal;
                    }

                    error = "路径 '" + Text + "' 止于非标量：" + DescribeBranchErrors(branchErrors);
                    return null;
                }

                if (next.Count == 0)
                {
                    error = "路径 '" + Text + "' 的第 " + Position(i) + " 段 '" + segment
                        + "' 之后还有段，但该段无法继续：" + DescribeBranchErrors(branchErrors);
                    return null;
                }

                current = Distinct(next);
            }

            error = "路径 '" + Text + "' 没有可解析的段。";
            return null;
        }

        /// <summary>
        ///     从**解码树**按路径取值（运行期路由用）。
        /// </summary>
        /// <param name="tree">根解码结果（编译式通道的字典树）。</param>
        /// <param name="path">已解析的路径。</param>
        /// <param name="value">取到的值（成功）。</param>
        /// <param name="error">失败时的可点名错误。</param>
        /// <returns>是否取到。</returns>
        public static bool TryResolveValue(
            IReadOnlyDictionary<string, object?> tree,
            MSpecServerPath path,
            out object? value,
            out string? error)
        {
            if (tree is null)
            {
                throw new ArgumentNullException(nameof(tree));
            }

            if (path is null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            value = null;
            error = null;
            object? node = tree;
            StringBuilder walked = new();
            foreach (MSpecServerPathSegment segment in path.Segments)
            {
                if (walked.Length > 0)
                {
                    walked.Append('.');
                }

                walked.Append(segment.Name);
                if (node is not IReadOnlyDictionary<string, object?> container)
                {
                    error = "路径 '" + path.Text + "' 在第 '" + walked + "' 段断掉：上一级不是结构体（实际 "
                        + (node is null ? "null" : node.GetType().Name) + "）。";
                    return false;
                }

                if (!container.TryGetValue(segment.Name, out object? member))
                {
                    error = "路径 '" + path.Text + "' 在 '" + walked + "' 处取不到：解码树里没有该成员（可用："
                        + DescribeKeys(container) + "）。";
                    return false;
                }

                node = member;
                if (segment.Index is int index)
                {
                    walked.Append('[').Append(index.ToString(CultureInfo.InvariantCulture)).Append(']');
                    if (node is null || node is string || node is not IEnumerable elements)
                    {
                        error = "路径 '" + path.Text + "' 在 '" + walked + "' 处断掉：该成员不是数组（实际 "
                            + (node is null ? "null" : node.GetType().Name) + "）。";
                        return false;
                    }

                    List<object?> items = [];
                    foreach (object? item in elements)
                    {
                        items.Add(item);
                    }

                    if (index < 0 || index >= items.Count)
                    {
                        error = "路径 '" + path.Text + "' 的下标越界：'" + walked + "' 实际只有 "
                            + items.Count.ToString(CultureInfo.InvariantCulture) + " 个元素。";
                        return false;
                    }

                    node = items[index];
                }
            }

            value = node;
            return true;
        }

        /// <summary>
        ///     收集**应答根可达树**里的全部 <c>typeSwitch</c> 落点（路径 + switch）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         遍历口径与 <see cref="Validate"/> 一致：解码树把 <c>typeSwitch</c> 各 case 的字段**平铺**到
        ///         同一层，所以落点路径只看「哪个字段承载了那个类型」；数组字段不可静态寻址（元素不确定），
        ///         不向下走 —— 与路径校验「数组必须带下标」同一条口径。
        ///     </para>
        ///     <para>
        ///         🔴 必须有深度与访问两道闸：自引用类型（类型引用自身形成环）会让遍历不收敛。
        ///         深度上限 32 与「同一 <c>路径|类型名</c> 只走一次」足够覆盖真实语料的嵌套层级。
        ///     </para>
        /// </remarks>
        /// <param name="types">合并后语料的类型全集（键 = 类型名）。</param>
        /// <param name="root">路径起点类型（应答根）。</param>
        /// <returns>按遍历顺序的落点清单。</returns>
        public static List<MSpecServerPathCaseSite> CollectCaseSites(
            IReadOnlyDictionary<string, ComplexTypeDefinition> types,
            ComplexTypeDefinition root)
        {
            if (types is null)
            {
                throw new ArgumentNullException(nameof(types));
            }

            if (root is null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            List<MSpecServerPathCaseSite> sites = [];
            WalkCaseSites(types, root, string.Empty, 0, new HashSet<string>(StringComparer.Ordinal), sites);
            return sites;
        }

        private static void WalkCaseSites(
            IReadOnlyDictionary<string, ComplexTypeDefinition> types,
            ComplexTypeDefinition type,
            string path,
            int depth,
            HashSet<string> visited,
            List<MSpecServerPathCaseSite> sites)
        {
            if (depth > 32 || !visited.Add(path + "|" + type.Name))
            {
                return;
            }

            List<FieldDefinition> flat = [];
            CollectFields(FieldsOf(type), flat);
            foreach (FieldDefinition field in flat)
            {
                if (field is TypeSwitchField typeSwitch)
                {
                    sites.Add(new MSpecServerPathCaseSite(path, typeSwitch));
                }
            }

            foreach (FieldDefinition field in flat)
            {
                if (field is TypeSwitchField or ArrayField or ManualArrayField)
                {
                    continue;
                }

                string? name = FieldName(field);
                TypeReference? reference = TypeOf(field);
                if (name is null || reference is null || !reference.IsComplex || reference.ComplexTypeName is null)
                {
                    continue;
                }

                if (!types.TryGetValue(reference.ComplexTypeName, out ComplexTypeDefinition? child))
                {
                    continue;
                }

                WalkCaseSites(
                    types,
                    child,
                    path.Length == 0 ? name : path + "." + name,
                    depth + 1,
                    visited,
                    sites);
            }
        }

        /// <summary>把字段表**连同各 <c>typeSwitch</c> case 体内的字段**摊平（解码树的同形口径）。</summary>
        private static void CollectFields(IEnumerable<FieldDefinition> fields, List<FieldDefinition> collected)
        {
            foreach (FieldDefinition field in fields)
            {
                collected.Add(field);
                if (field is not TypeSwitchField typeSwitch)
                {
                    continue;
                }

                foreach (TypeSwitchCase caseStatement in typeSwitch.Cases)
                {
                    CollectFields(caseStatement.Fields, collected);
                }
            }
        }

        /// <summary>
        ///     把值写进**编码树**（应答模板求值的落点）：沿途缺的容器按需创建，数组段按下标扩容。
        /// </summary>
        /// <remarks>
        ///     编码树是 <c>Dictionary&lt;string, object&gt;</c>（编译式通道 <c>Enc_*</c> 的 values 形参），
        ///     嵌套容器同样建 <c>Dictionary&lt;string, object&gt;</c>、数组建 <c>List&lt;object?&gt;</c> —— 与
        ///     语料解码树同形，所以同一棵树上「先解码取值、再编码回写」不需要任何转换层。
        ///     <para>
        ///         🔴 这里**不做类型转换**：落什么值由调用方决定（字面量按模板文法解析、<c>@</c> 回显取
        ///         请求树原值、<c>$data</c> 取原语输出）。类型口径属于「语料声明的字段类型」，凭空做
        ///         long/double/string 互转会与 <c>[implicit]</c>/枚举/位宽的既有规则分叉。
        ///     </para>
        /// </remarks>
        /// <param name="tree">编码树（根字典）。</param>
        /// <param name="path">已解析的路径。</param>
        /// <param name="value">要落的值。</param>
        /// <param name="error">失败时的可点名错误（成功为 <c>null</c>）。</param>
        /// <returns>是否写入成功。</returns>
        public static bool TryAssign(
            Dictionary<string, object> tree,
            MSpecServerPath path,
            object? value,
            out string? error)
        {
            if (tree is null)
            {
                throw new ArgumentNullException(nameof(tree));
            }

            if (path is null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            error = null;
            object container = tree;
            for (int i = 0; i < path.Segments.Count; i++)
            {
                MSpecServerPathSegment segment = path.Segments[i];
                bool isLast = i == path.Segments.Count - 1;

                if (segment.Index is int index)
                {
                    if (container is not List<object?> list)
                    {
                        error = "路径 '" + path.Text + "' 的第 " + Position(i) + " 段 '" + segment
                            + "' 带下标，但上一级不是数组（实际 " + DescribeNode(container) + "）。";
                        return false;
                    }

                    while (list.Count <= index)
                    {
                        list.Add(null);
                    }

                    if (isLast)
                    {
                        list[index] = value;
                        return true;
                    }

                    if (list[index] is not Dictionary<string, object> childByName)
                    {
                        childByName = new Dictionary<string, object>(StringComparer.Ordinal);
                        list[index] = childByName;
                    }

                    container = childByName;
                    continue;
                }

                if (container is not Dictionary<string, object> dictionary)
                {
                    error = "路径 '" + path.Text + "' 的第 " + Position(i) + " 段 '" + segment
                        + "' 落不进去：上一级不是结构体（实际 " + DescribeNode(container) + "）。";
                    return false;
                }

                if (isLast)
                {
                    dictionary[segment.Name] = value!;
                    return true;
                }

                if (!dictionary.TryGetValue(segment.Name, out object? existing) || existing is null)
                {
                    Dictionary<string, object> child = new(StringComparer.Ordinal);
                    dictionary[segment.Name] = child;
                    container = child;
                }
                else
                {
                    container = existing;
                }
            }

            error = "路径 '" + path.Text + "' 没有可写入的段。";
            return false;
        }

        /// <summary>
        ///     把解码树摊平成「点路径 → 文本值」（含数组元素 <c>name[i]</c>）。
        /// </summary>
        /// <remarks>
        ///     运行期把摊平结果同时用于两件事：① 原语（put/lookup/dump）的键值面；② 断言/诊断读数
        ///     （二进制封套没有文本段，`Pairs` 只能从这里来）。<c>null</c>（缺省的 optional）不落项。
        /// </remarks>
        /// <param name="tree">根解码结果。</param>
        /// <returns>点路径 → 归一化文本。</returns>
        public static Dictionary<string, string> Flatten(IReadOnlyDictionary<string, object?> tree)
        {
            if (tree is null)
            {
                throw new ArgumentNullException(nameof(tree));
            }

            Dictionary<string, string> flattened = new(StringComparer.Ordinal);
            FlattenInto(tree, string.Empty, flattened);
            return flattened;
        }

        /// <summary>
        ///     数值归一：数值一律走不变文化（<c>byte 3</c> → <c>"3"</c>），布尔 → <c>true</c>/<c>false</c>，
        ///     枚举成员名/文本原样。
        /// </summary>
        /// <param name="value">解码树里的值。</param>
        /// <returns>文本形态（<c>null</c> ⇒ <c>null</c>：缺省的 optional 字段）。</returns>
        public static string? NormalizeValue(object? value)
        {
            if (value is null)
            {
                return null;
            }

            if (value is string text)
            {
                return text;
            }

            if (value is bool flag)
            {
                return flag ? "true" : "false";
            }

            if (value is sbyte or byte or short or ushort or int or uint or long or ulong)
            {
                return ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
            }

            if (value is float single)
            {
                return single.ToString("R", CultureInfo.InvariantCulture);
            }

            if (value is double number)
            {
                return number.ToString("R", CultureInfo.InvariantCulture);
            }

            if (value is decimal money)
            {
                return money.ToString(CultureInfo.InvariantCulture);
            }

            if (value is IEnumerable sequence)
            {
                List<string> parts = [];
                foreach (object? item in sequence)
                {
                    parts.Add(NormalizeValue(item) ?? "null");
                }

                return string.Join(",", parts);
            }

            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static MSpecServerPathSegment ParseSegment(string text, int index, string piece)
        {
            string trimmed = piece.Trim();
            if (trimmed.Length == 0)
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段为空（多余的点或前后有点）。");
            }

            int bracket = trimmed.IndexOf('[');
            if (bracket < 0)
            {
                if (trimmed.IndexOf(']') >= 0)
                {
                    throw new MSpecServerPathException(
                        "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed + "' 只有 ']' 没有 '['。");
                }

                EnsureName(text, index, trimmed);
                return new MSpecServerPathSegment(trimmed, null);
            }

            if (!trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed
                    + "' 的下标形式非法：应为 name[十进制整数]，且 ']' 必须在段尾（不支持切片/表达式）。");
            }

            if (trimmed.IndexOf(']') != trimmed.Length - 1)
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed + "' 在 ']' 之后还有内容。");
            }

            string name = trimmed[..bracket].Trim();
            EnsureName(text, index, name);
            string digits = trimmed[(bracket + 1)..^1].Trim();
            if (digits.Length == 0)
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed + "' 的下标为空（形如 name[0]）。");
            }

            foreach (char character in digits)
            {
                if (character < '0' || character > '9')
                {
                    throw new MSpecServerPathException(
                        "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed
                        + "' 的下标非法：只允许十进制非负整数（不支持 items[x] / 切片 / 表达式）。");
                }
            }

            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + trimmed + "' 的下标超出 Int32 范围。");
            }

            return new MSpecServerPathSegment(name, parsed);
        }

        private static void EnsureName(string text, int index, string name)
        {
            if (name.Length == 0)
            {
                throw new MSpecServerPathException(
                    "路径 '" + text + "' 的第 " + Position(index) + " 段缺少成员名。");
            }

            for (int i = 0; i < name.Length; i++)
            {
                char character = name[i];
                bool isLetter = (character >= 'a' && character <= 'z')
                    || (character >= 'A' && character <= 'Z')
                    || character == '_';
                bool isDigit = character >= '0' && character <= '9';
                if (!isLetter && !(isDigit && i > 0))
                {
                    throw new MSpecServerPathException(
                        "路径 '" + text + "' 的第 " + Position(index) + " 段 '" + name
                        + "' 不是合法成员名（字母/下划线开头，后接字母/数字/下划线）。");
                }
            }
        }

        private static string Position(int zeroBased) => (zeroBased + 1).ToString(CultureInfo.InvariantCulture);

        /// <summary>
        ///     解析「根类型的判别参数」终点（**单段**路径）：参数不上线，但它是声明的静态事实。
        /// </summary>
        /// <remarks>
        ///     只在同层没有同名成员时才会被调用（<see cref="Validate"/> 里「成员优先」），所以给字段与参数同名时
        ///     线上取值仍然赢 —— 守卫读的是解码树，判据不能被一个不上线的参数抢走。
        /// </remarks>
        /// <param name="rootParameters">根类型的形参表。</param>
        /// <param name="segment">当前路径段。</param>
        /// <param name="index">段的零基位置（诊断用）。</param>
        /// <param name="isLast">是否最后一段。</param>
        /// <param name="root">路径起点类型。</param>
        /// <param name="error">命中但形态非法时的可点名错误（不是参数名时为 <c>null</c>）。</param>
        /// <returns>命中且合法 ⇒ 终点；不是参数名 ⇒ <c>null</c>。</returns>
        private static MSpecServerPathTarget? ResolveRootParameter(
            IReadOnlyList<Argument> rootParameters,
            MSpecServerPathSegment segment,
            int index,
            bool isLast,
            ComplexTypeDefinition root,
            out string? error)
        {
            error = null;
            Argument? matched = null;
            foreach (Argument argument in rootParameters)
            {
                if (string.Equals(argument.Name, segment.Name, StringComparison.Ordinal))
                {
                    matched = argument;
                    break;
                }
            }

            if (matched is null)
            {
                return null;
            }

            if (segment.Index is not null)
            {
                error = "路径段 '" + segment + "' 非法：根类型 '" + root.Name + "' 的判别参数 '" + segment.Name
                    + "' 没有下标（它不是数组）。";
                return null;
            }

            if (!isLast)
            {
                error = "路径的第 " + Position(index) + " 段 '" + segment.Name
                    + "' 是根类型 '" + root.Name + "' 的判别参数（不是结构体），之后不能再有段。";
                return null;
            }

            MSpecDataType? dataType = matched.Type.IsComplex ? null : matched.Type.DataType;
            if (dataType is null)
            {
                error = "根类型 '" + root.Name + "' 的判别参数 '" + segment.Name + "' 是结构类型（"
                    + (matched.Type.ComplexTypeName ?? "?") + "），声明面无法以路径取它的标量值。";
                return null;
            }

            return new MSpecServerPathTarget(
                MSpecServerPathValueKind.Scalar,
                root.Name,
                segment.Name,
                null,
                [],
                dataType.Size,
                dataType.Base,
                [],
                isRootParameter: true);
        }

        private static string? ResolveCaseName(
            MSpecServerPathSegment segment,
            bool isLast,
            int index,
            List<ComplexTypeDefinition> current,
            out MSpecServerPathTarget? target)
        {
            target = null;
            if (segment.Index is not null)
            {
                return "路径段 '" + segment + "' 非法：'" + CaseNameSegment + "' 没有下标（它是 case 名本身）。";
            }

            if (!isLast)
            {
                return "路径的第 " + Position(index) + " 段 '" + CaseNameSegment + "' 必须是最后一段"
                    + "（case 名不是结构体，不能再往下取成员）。";
            }

            List<string> caseNames = [];
            bool anySwitch = false;
            List<string> owners = [];
            foreach (ComplexTypeDefinition type in current)
            {
                List<TypeSwitchField> switches = [];
                CollectTypeSwitches(FieldsOf(type), switches);
                if (switches.Count == 0)
                {
                    continue;
                }

                anySwitch = true;
                if (!owners.Contains(type.Name, StringComparer.Ordinal))
                {
                    owners.Add(type.Name);
                }

                foreach (TypeSwitchField typeSwitch in switches)
                {
                    foreach (TypeSwitchCase caseStatement in typeSwitch.Cases)
                    {
                        if (caseStatement.Name.Length == 0)
                        {
                            continue;
                        }

                        if (!caseNames.Contains(caseStatement.Name, StringComparer.Ordinal))
                        {
                            caseNames.Add(caseStatement.Name);
                        }
                    }
                }
            }

            if (!anySwitch)
            {
                return "'" + CaseNameSegment + "' 在类型 " + DescribeTypes(current)
                    + " 上不存在：该保留字只表示同层 typeSwitch 的 case 名，而这些类型没有 typeSwitch。";
            }

            if (caseNames.Count == 0)
            {
                return "类型 " + string.Join(", ", owners) + " 的 typeSwitch 没有任何带名字的 case，"
                    + "'" + CaseNameSegment + "' 无从取值。";
            }

            target = new MSpecServerPathTarget(
                MSpecServerPathValueKind.CaseName,
                string.Join(",", owners),
                CaseNameSegment,
                null,
                [],
                null,
                null,
                caseNames);
            return null;
        }

        private static MSpecServerPathTarget? ResolveMember(
            MemberCandidate candidate,
            MSpecServerPathSegment segment,
            int index,
            bool isLast,
            IReadOnlyDictionary<string, ComplexTypeDefinition> types,
            List<ComplexTypeDefinition> next,
            List<string> branchErrors,
            bool allowArrayTerminal)
        {
            string owner = candidate.Owner.Name;
            string? pathPrefix = "路径第 " + Position(index) + " 段 '" + segment + "'";

            bool isArray = candidate.Field is ArrayField or ManualArrayField;
            if (segment.Index is int elementIndex)
            {
                if (!isArray)
                {
                    branchErrors.Add(pathPrefix + " 带了下标 [" + elementIndex.ToString(CultureInfo.InvariantCulture)
                        + "]，但类型 '" + owner + "' 的该成员不是数组。");
                    return null;
                }
            }
            else if (isArray)
            {
                if (isLast && allowArrayTerminal)
                {
                    // 数组本体作为落点（应答模板的 $data / outputPath）：值整个落在这个字段上，
                    // 元素类型/个数由语料（count / byteCount 一类隐式字段）与供给值共同决定。
                    return new MSpecServerPathTarget(
                        MSpecServerPathValueKind.Scalar,
                        owner,
                        segment.Name,
                        null,
                        [],
                        null,
                        null,
                        [],
                        isArray: true,
                        arrayElementBase: ArrayElementBaseOf(candidate.Field));
                }

                if (isLast)
                {
                    branchErrors.Add(pathPrefix + " 止于数组字段（数组不是标量：需要 name[0] 或继续取元素成员）。");
                }
                else
                {
                    branchErrors.Add(pathPrefix + " 是数组字段，必须带下标才能继续（形如 "
                        + segment.Name + "[0]）。");
                }

                return null;
            }

            TypeReference? reference = TypeOf(candidate.Field);
            if (reference is null)
            {
                MSpecDataType? scalarField = ScalarTypeOf(candidate.Field);
                if (!isLast)
                {
                    branchErrors.Add(pathPrefix + " 是标量字段（" + DescribeScalar(scalarField)
                        + "），之后不能再有段。");
                    return null;
                }

                return new MSpecServerPathTarget(
                    MSpecServerPathValueKind.Scalar,
                    owner,
                    segment.Name,
                    null,
                    [],
                    scalarField?.Size,
                    scalarField?.Base,
                    []);
            }

            if (!reference.IsComplex)
            {
                if (!isLast)
                {
                    branchErrors.Add(pathPrefix + " 是标量字段（" + DescribeScalar(reference.DataType)
                        + "），之后不能再有段。");
                    return null;
                }

                return new MSpecServerPathTarget(
                    MSpecServerPathValueKind.Scalar,
                    owner,
                    segment.Name,
                    null,
                    [],
                    reference.DataType?.Size,
                    reference.DataType?.Base,
                    []);
            }

            string complexName = reference.ComplexTypeName!;
            if (!types.TryGetValue(complexName, out ComplexTypeDefinition? referenced))
            {
                branchErrors.Add(pathPrefix + " 引用的类型 '" + complexName + "' 在合并后的语料里不存在。");
                return null;
            }

            if (referenced is EnumDefinition enumType)
            {
                if (!isLast)
                {
                    branchErrors.Add(pathPrefix + " 是枚举字段（" + enumType.Name + "），之后不能再有段。");
                    return null;
                }

                List<string> members = [];
                foreach (EnumValue value in enumType.Values)
                {
                    members.Add(value.Name);
                }

                return new MSpecServerPathTarget(
                    MSpecServerPathValueKind.Enumeration,
                    owner,
                    segment.Name,
                    enumType.Name,
                    members,
                    null,
                    null,
                    []);
            }

            if (referenced is DataIoDefinition)
            {
                branchErrors.Add(pathPrefix + " 引用 dataIo 类型 '" + complexName
                    + "'（成员在 case 里、由外部数据点驱动），路径不能穿过它。");
                return null;
            }

            if (isLast)
            {
                branchErrors.Add(pathPrefix + " 止于复杂类型 '" + complexName
                    + "'（结构体不是标量：需要继续到内部字段）。");
                return null;
            }

            next.Add(referenced);
            return null;
        }

        private static IEnumerable<FieldDefinition> LevelFields(ComplexTypeDefinition type)
        {
            foreach (FieldDefinition field in FieldsOf(type))
            {
                yield return field;
                // 解码树把 typeSwitch 各 case 的字段**平铺**进同一层（含嵌套 switch）。
                foreach (FieldDefinition nested in CaseFields(field))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<FieldDefinition> CaseFields(FieldDefinition field)
        {
            if (field is not TypeSwitchField typeSwitch)
            {
                yield break;
            }

            foreach (TypeSwitchCase caseStatement in typeSwitch.Cases)
            {
                foreach (FieldDefinition inner in caseStatement.Fields)
                {
                    yield return inner;
                    foreach (FieldDefinition deep in CaseFields(inner))
                    {
                        yield return deep;
                    }
                }
            }
        }

        private static void CollectTypeSwitches(IEnumerable<FieldDefinition> fields, List<TypeSwitchField> collected)
        {
            foreach (FieldDefinition field in fields)
            {
                if (field is not TypeSwitchField typeSwitch)
                {
                    continue;
                }

                collected.Add(typeSwitch);
                foreach (TypeSwitchCase caseStatement in typeSwitch.Cases)
                {
                    CollectTypeSwitches(caseStatement.Fields, collected);
                }
            }
        }

        private static IEnumerable<FieldDefinition> FieldsOf(ComplexTypeDefinition type)
        {
            if (type is TypeDefinition plain)
            {
                return plain.Fields;
            }

            if (type is DiscriminatedTypeDefinition discriminated)
            {
                return discriminated.Fields;
            }

            return [];
        }

        /// <summary>数组终点的元素基础类型词（<c>[array byte …]</c> ⇒ <c>byte</c>）。</summary>
        /// <param name="field">终点字段。</param>
        /// <returns>元素类型词；非数组字段返回 <c>null</c>。</returns>
        private static string? ArrayElementBaseOf(FieldDefinition field) =>
            field switch
            {
                ArrayField array => array.Type.DataType?.Base,
                ManualArrayField manualArray => manualArray.Type.DataType?.Base,
                _ => null
            };

        private static TypeReference? TypeOf(FieldDefinition field) =>
            field switch
            {
                SimpleField simple => simple.Type,
                ConstField constant => constant.Type,
                OptionalField optional => optional.Type,
                ArrayField array => array.Type,
                VirtualField virtualField => virtualField.Type,
                EnumField enumField => enumField.Type,
                DiscriminatorField discriminator => discriminator.Type,
                ManualField manual => manual.Type,
                ManualArrayField manualArray => manualArray.Type,
                PeekField peek => peek.Type,
                AssertField assertion => assertion.Type,
                AbstractField @abstract => @abstract.Type,
                _ => null
            };

        private static MSpecDataType? ScalarTypeOf(FieldDefinition field) =>
            field switch
            {
                ImplicitField implicitField => implicitField.Type,
                ChecksumField checksum => checksum.Type,
                PaddingField padding => padding.Type,
                _ => null
            };

        private static string? FieldName(FieldDefinition field) =>
            field switch
            {
                SimpleField simple => simple.Name,
                ConstField constant => constant.Name,
                ImplicitField implicitField => implicitField.Name,
                OptionalField optional => optional.Name,
                ArrayField array => array.Name,
                VirtualField virtualField => virtualField.Name,
                EnumField enumField => enumField.Name,
                DiscriminatorField discriminator => discriminator.Name,
                ManualField manual => manual.Name,
                ManualArrayField manualArray => manualArray.Name,
                PeekField peek => peek.Name,
                AssertField assertion => assertion.Name,
                AbstractField @abstract => @abstract.Name,
                PaddingField padding => padding.Name,
                _ => null
            };

        private static List<ComplexTypeDefinition> Distinct(List<ComplexTypeDefinition> types)
        {
            List<ComplexTypeDefinition> distinct = [];
            foreach (ComplexTypeDefinition type in types)
            {
                bool seen = false;
                foreach (ComplexTypeDefinition existing in distinct)
                {
                    if (string.Equals(existing.Name, type.Name, StringComparison.Ordinal))
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    distinct.Add(type);
                }
            }

            return distinct;
        }

        private static MSpecServerPathTarget MergeTargets(MSpecServerPathTarget left, MSpecServerPathTarget right)
        {
            MSpecServerPathValueKind kind = left.Kind;
            if (right.Kind > kind)
            {
                kind = right.Kind;
            }

            List<string> members = [.. left.EnumMembers];
            foreach (string member in right.EnumMembers)
            {
                if (!members.Contains(member, StringComparer.Ordinal))
                {
                    members.Add(member);
                }
            }

            List<string> cases = [.. left.CaseNames];
            foreach (string caseName in right.CaseNames)
            {
                if (!cases.Contains(caseName, StringComparer.Ordinal))
                {
                    cases.Add(caseName);
                }
            }

            int? bitWidth = left.BitWidth;
            if (right.BitWidth is int rightWidth && (bitWidth is not int leftWidth || rightWidth < leftWidth))
            {
                bitWidth = rightWidth;
            }

            return new MSpecServerPathTarget(
                kind,
                left.TypeName == right.TypeName ? left.TypeName : left.TypeName + "," + right.TypeName,
                left.FieldName,
                left.EnumTypeName ?? right.EnumTypeName,
                members,
                bitWidth,
                left.ScalarBase ?? right.ScalarBase,
                cases,
                left.IsArray || right.IsArray,
                left.IsRootParameter || right.IsRootParameter,
                left.ArrayElementBase ?? right.ArrayElementBase);
        }

        private static string DescribeTypes(List<ComplexTypeDefinition> types)
        {
            List<string> names = [];
            foreach (ComplexTypeDefinition type in types)
            {
                names.Add("'" + type.Name + "'");
            }

            return string.Join(", ", names);
        }

        private static string DescribeKind(ComplexTypeDefinition type) =>
            type switch
            {
                EnumDefinition => "枚举类型（enum）",
                DataIoDefinition => "dataIo 类型",
                _ => "未支持的类型（" + type.GetType().Name + "）"
            };

        private static string DescribeScalar(MSpecDataType? type)
        {
            if (type is null)
            {
                return "?";
            }

            return type.Base + (type.Size is int size ? " " + size.ToString(CultureInfo.InvariantCulture) : string.Empty);
        }

        private static string DescribeBranchErrors(List<string> branchErrors) =>
            branchErrors.Count == 0 ? "（无分支可解释）" : string.Join("；", branchErrors);

        private static string DescribeNode(object? node) =>
            node is null ? "null" : node.GetType().Name;

        private static string DescribeKeys(IReadOnlyDictionary<string, object?> container)
        {
            List<string> keys = [];
            foreach (KeyValuePair<string, object?> pair in container)
            {
                keys.Add(pair.Key);
            }

            return keys.Count == 0 ? "（空）" : string.Join(", ", keys);
        }

        private static void FlattenInto(
            IReadOnlyDictionary<string, object?> node,
            string prefix,
            Dictionary<string, string> flattened)
        {
            foreach (KeyValuePair<string, object?> pair in node)
            {
                string path = prefix.Length == 0 ? pair.Key : prefix + "." + pair.Key;
                if (pair.Value is null)
                {
                    // 缺省的 optional 字段在解码树里可能是 null —— 不落项（下游按「取不到」处理）。
                    continue;
                }

                if (pair.Value is IReadOnlyDictionary<string, object?> child)
                {
                    FlattenInto(child, path, flattened);
                    continue;
                }

                if (pair.Value is not string && pair.Value is IEnumerable sequence)
                {
                    FlattenSequence(sequence, path, flattened);
                    continue;
                }

                flattened[path] = NormalizeValue(pair.Value) ?? string.Empty;
            }
        }

        private static void FlattenSequence(IEnumerable sequence, string path, Dictionary<string, string> flattened)
        {
            List<string> scalars = [];
            int index = 0;
            foreach (object? item in sequence)
            {
                if (item is IReadOnlyDictionary<string, object?> element)
                {
                    FlattenInto(element, path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]", flattened);
                }
                else
                {
                    scalars.Add(NormalizeValue(item) ?? string.Empty);
                }

                index++;
            }

            if (scalars.Count > 0)
            {
                flattened[path] = string.Join(",", scalars);
            }
        }

        private sealed class MemberCandidate
        {
            public MemberCandidate(FieldDefinition field, ComplexTypeDefinition owner)
            {
                Field = field;
                Owner = owner;
            }

            public FieldDefinition Field { get; }

            public ComplexTypeDefinition Owner { get; }
        }
    }
}
