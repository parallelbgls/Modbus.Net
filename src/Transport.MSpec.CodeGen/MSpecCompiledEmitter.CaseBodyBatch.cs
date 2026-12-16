using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Transport.MSpec.Ast;
using MSpecAttribute = Transport.MSpec.Ast.Attribute;

namespace Transport.MSpec.CodeGen
{
    internal static partial class MSpecCompiledEmitter
    {
        private sealed partial class Emitter
        {
            /// <summary>
            ///     一条 typeSwitch 的案例体批：案例**去重**后各捕获一份，判别式分支只记下标。
            /// </summary>
            /// <remarks>
            ///     encode/len 的判别式是三层（裸 <c>_type</c> 名 / 分层键 / 判别值），同一个案例会出现三次。
            ///     拆分后三条分支共用一个局部函数，生成物因此比拆分前**更小**（同一份案例体不再铺三遍）。
            /// </remarks>
            private sealed class CaseBodyBatch
            {
                public List<TypeSwitchCase> Cases { get; } = new();

                public List<string> Bodies { get; } = new();

                /// <summary>判别式文本，顺序即 <c>if / else if</c> 链。</summary>
                public List<string> Conditions { get; } = new();

                /// <summary>第 i 条判据落到哪个案例（<see cref="Cases" /> 的下标）。</summary>
                public List<int> BranchToCase { get; } = new();

                public void AddCondition(string condition, TypeSwitchCase caseStmt)
                {
                    int index = -1;
                    for (int i = 0; i < Cases.Count; i++)
                    {
                        if (ReferenceEquals(Cases[i], caseStmt))
                        {
                            index = i;
                            break;
                        }
                    }

                    if (index < 0)
                    {
                        index = Cases.Count;
                        Cases.Add(caseStmt);
                    }

                    Conditions.Add(condition);
                    BranchToCase.Add(index);
                }

                public void Capture(Func<TypeSwitchCase, string> capture)
                {
                    foreach (TypeSwitchCase caseStmt in Cases)
                    {
                        Bodies.Add(capture(caseStmt));
                    }
                }
            }
        }
    }
}
