namespace Transport.MSpec.Compiled
{
    /// <summary>
    ///     值字典的**标记键契约**：与具体介质无关（二进制 / JSON / HTML 三条通道共用同一套
    ///     <c>_type</c> 家族键），生成代码与运行期引擎都指这里。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         本类只放「非 wire 成员的后端标记键」这一个面：键名属于**通道契约**，不属于任何一侧的实现。
    ///         这些键是通道契约，不属于任何一侧的实现：生成代码与运行期上下文都由这里取值，
    ///         因此单独成类，避免任一侧「顺理成章」地把它当成自己的私有物。
    ///     </para>
    ///     <para>
    ///     🔴 常量落在 <c>Compiled</c> 而不是引擎侧的理由：生成代码与产品 codec 的依赖必须活在
    ///     运行期求值引擎之外。引擎侧的 <c>历史引擎.TypeKeyPrefix</c> 是这里的**别名常量**
    ///     （值恒等，编译期内联）。
    ///     </para>
    /// </remarks>
    public static class MSpecCompiledKeys
    {
        /// <summary>
        ///     嵌套级 <c>typeSwitch</c> 判别键的作用域前缀：<c>_type.&lt;discriminator&gt;</c> 键与最外层
        ///     的 <c>_type</c> 同住在值字典里而不相撞。
        /// </summary>
        /// <remarks>
        ///     多判别器开关（如 <c>[typeSwitch service,connected]</c>）把全部判别器名用 <c>.</c>
        ///     连起来，因此「不同层级复用同一判别器名」仍能拿到不同的键。复合键形如
        ///     <c>_type.revision</c> —— 产品侧按 <c>TypeKeyPrefix + &lt;判别器名&gt;</c> 读回本层 case 名。
        /// </remarks>
        public const string TypeKeyPrefix = "_type.";

        /// <summary>
        ///     <c>[manual]</c> 字段的**声明类型名**注入键：编码期由通道写进活的
        ///     <see cref="Transport.MSpec.Runtime.SerializeContext.Variables" />，<c>STATIC_CALL</c>
        ///     处理器据此还原上游 <c>value.getDeclaringClass()</c> 那一层被本引擎擦除的信息
        ///     （宿主 codec 的枚举名→raw 反查靠它选声明表）。
        /// </summary>
        /// <remarks>
        ///     键以 <c>_</c> 开头，表示它是**通道标记**、不是线上的字段名；与 <c>_type</c> 家族同一
        ///     命名面，语料里不得出现同名字段。注入窗口 = 该 manual 字段求值期间，通道负责复原，
        ///     一个字段的声明类型不会泄漏给下一个字段。
        /// </remarks>
        public const string DeclaredEnumTypeVariable = "_declEnumType";
    }
}
