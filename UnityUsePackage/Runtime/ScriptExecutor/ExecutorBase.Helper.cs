#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;
#if UNITY_EDITOR
using UnityUse.Editor;
#endif

namespace UnityUse.ScriptExecutor
{
    public abstract partial class ExecutorBase
    {
        #region Helpers

        /// <summary>
        /// 赋值操作。返回目标实际持有的值——脚本变量按声明类型物化后可能已被转换（NU-112）。
        /// valueNode：值的源表达式，用来判断整型常量（NU-106）。数值的复合赋值 / 自增不经过这里
        ///（TryExecuteCompoundAssignment 与 ComputeIncrementValue 已按 C# 语义算好）。
        /// </summary>
        protected object AssignValue(Expression target, object value, Expression? valueNode = null)
        {
            // 委托封禁（2026-10）：对象成员/索引器写拒绝真委托值——事件订阅等会把未检查
            // 代码延迟到沙盒外执行。脚本变量赋值（ScriptLambda 令牌/惰性值留在脚本侧）不受限
            if (value is Delegate && !(target is IdentifierExpression))
                throw new ScriptRuntimeException(target.Line, target.Column,
                    RuntimeTypeGuard.DelegateValueBlockedMessage("Storing into an object member",
                        "Event subscriptions would defer unchecked code past the script. Keep the value in a " +
                        "script variable if you only need to inspect it (f.Method)."));

            switch (target)
            {
                case IdentifierExpression ident:
                    // 变量赋值 - 变量必须已声明
                    if (_context.ContainsVariable(ident.Name))
                    {
                        // 显式类型声明：按声明类型绑定。
                        // lambda 例外（2026-10 存储支持→惰性令牌）：委托类型的已声明变量接收
                        // 脚本 lambda 时只校验形状（ToDelegate 守白名单），令牌原样落槽——
                        // 真委托只在实参漏斗现造现用（2026-10 委托封禁：真委托值是惰性数据）
                        var declaredType = _context.GetVariableDeclaredType(ident.Name);
                        if (_context.GetVariableBindingKind(ident.Name) == VariableBindingKind.LoopVariable)
                        {
                            throw new ScriptRuntimeException(ident.Line, ident.Column,
                                $"Cannot assign to foreach iteration variable '{ident.Name}' — it is read-only " +
                                "(C# rejects this at compile time — CS1654). Copy it into a separate variable " +
                                "if you need to mutate: var copy = item; ...");
                        }
                        if (declaredType != null && value is ScriptLambda assignLambda &&
                            typeof(Delegate).IsAssignableFrom(declaredType))
                            assignLambda.ToDelegate(declaredType); // 校验后弃置结果
                        else if (declaredType != null)
                        {
                            var isConstant = IsConstantExpression(valueNode);
                            var binding = TryBindToDeclaredType(value, declaredType, isConstant, out var bound);
                            if (binding != TypeBinding.Compatible)
                            {
                                throw new ScriptRuntimeException(ident.Line, ident.Column,
                                    DescribeVariableBindingFailure(binding, value, declaredType, isConstant, ident.Name));
                            }
                            value = bound!;
                        }
                        _context.SetVariable(ident.Name, value);
                    }
                    else if (_context.BuiltinVariables.ContainsKey(ident.Name))
                    {
                        _context.BuiltinVariables[ident.Name] = value;
                    }
                    else
                    {
                        // 变量未声明，报错
                        throw new ScriptRuntimeException(ident.Line, ident.Column,
                            $"Variable '{ident.Name}' is not declared. Use 'var {ident.Name} = ...' to declare it first.");
                    }

                    break;

                case MemberAccessExpression memberAccess:
                    // 成员赋值（owner 求值与写入分离:复合赋值/自增需要目标地址只求值一次）
                    // struct 数组元素成员赋值先拦截（arr[i].field = v 对值类型数组是 C# 合法的原地修改，
                    // 此前对元素副本 SetProperty 后静默丢弃；List<T> 索引器根保持 CS1612 报错）
                    if (TryAssignStructArrayElementMember(memberAccess, value, null))
                        break;
                    AssignMemberChain(memberAccess, value, null);
                    break;

                case IndexerExpression indexer:
                    WriteIndexerValue(EvaluateExpression(indexer.Target), EvaluateExpression(indexer.Index),
                        value, indexer, valueIsConstant: IsConstantExpression(valueNode));
                    break;

                default:
                    throw new ScriptRuntimeException(target.Line, target.Column,
                        "Invalid assignment target");
            }

            return value;
        }

        /// <summary>
        /// 成员写入（owner 已求值）。从 AssignValue 因子化:复合赋值/自增需要 owner 只求值一次,
        /// 写侧不再重复求值目标链。行为与原分支完全一致(静态成员/SerializedObject/反射三分诊断)。
        /// </summary>
        private void AssignMemberToObject(object? targetObj, MemberAccessExpression memberAccess, object value)
        {
            // 静态成员赋值：目标求值为类型引用（Type.StaticField = x /
            // Type.StaticProp = x）。此前会落入实例路径并静默失败。
            if (targetObj is TypeReference typeRef)
            {
                SetStaticMember(typeRef.Type, memberAccess.MemberName, value,
                    memberAccess.Line, memberAccess.Column);
                return;
            }
            if (targetObj is StaticMemberReference staticRef)
            {
                SetStaticMember(staticRef.Type, memberAccess.MemberName, value,
                    memberAccess.Line, memberAccess.Column);
                return;
            }

            if (targetObj != null)
            {
                bool memberSet = false;
#if UNITY_EDITOR
                // 仅编辑器非 Play 模式：优先使用 SerializedObject（支持 Undo 和持久化）；
                // 用 TrySetProperty 避免对非序列化属性（name/position 等）的正常反射回退产生噪音 Warning
                if (!Application.isPlaying && targetObj is UnityEngine.Object unityObj)
                {
                    memberSet = PropUtils.TrySetProperty(unityObj, memberAccess.MemberName, value);
                }
#endif
#if UNITY_EDITOR
                // NU-111 运行期归因：SerializedProperty 不是 UnityEngine.Object，上面的
                // SerializedObject 分支够不到，类型化 value setter 走下面的反射路径——Unity
                // 对不兼容槽的拒收是「控制台报错 + 不写值」（不抛异常），hint 在写入前
                // 比对槽型补上；写入本身照常执行（不改语义）
                if (targetObj is UnityEditor.SerializedProperty serializedProperty)
                    SerializedPropertyWriteAdvisor.AdviseOnWrite(serializedProperty, memberAccess, _context.RuntimeHints);
#endif
                if (!memberSet)
                {
#if UNITY_EDITOR
                    // NU-202：反射兜底写入此前不记 Undo、不标脏（transform.position = v 不可撤销，
                    // 与 CSharpCompatibility §3 的声明不符——上面的 SerializedObject 分支只覆盖
                    // 序列化成员，无同名序列化字段的属性都落这里）。对 UnityEngine.Object 目标补
                    // 一次赋值一条 Undo（IncrementCurrentGroup + RecordObject + Collapse，与
                    // PropUtils 真实 setter 路径同款；快照无变更不产生空撤销项，失败路径无痕）
                    // + 成功后 SetDirty（持久资产因此不再落入 NU-148 的"没标脏不会存"披露——
                    // 消费端按 IsDirty 过滤兜住）；纯 C# 对象无 Undo 概念，照旧直写
                    if (!Application.isPlaying && targetObj is UnityEngine.Object undoTarget)
                    {
                        UnityEditor.Undo.IncrementCurrentGroup();
                        var undoGroup = UnityEditor.Undo.GetCurrentGroup();
                        try
                        {
                            UnityEditor.Undo.RecordObject(undoTarget, $"Set {memberAccess.MemberName}");
                            memberSet = ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);
                            if (memberSet)
                                UnityEditor.EditorUtility.SetDirty(undoTarget);
                        }
                        finally
                        {
                            UnityEditor.Undo.CollapseUndoOperations(undoGroup);
                        }
                    }
                    else
#endif
                    {
                        memberSet = ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);
                    }
                }

                if (!memberSet)
                {
                    var type = targetObj.GetType();

                    // fake-null 分型（2026-11-17 run3e ISSUE-3）：Unity 重载 ==null 的目标
                    //（GetComponent 未命中的占位符/已销毁对象）上 setter 必抛 NRE，旧文案把它
                    // 并进 "value type incompatible (Single → Single)"——类型明明相同，纯误导
                    if (targetObj is UnityEngine.Object fakeNull && fakeNull == null)
                    {
                        throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                            $"Cannot set '{memberAccess.MemberName}' — the target {type.Name} is null " +
                            "(Unity fake-null: the component/object is missing or destroyed; a GetComponent " +
                            "miss returns this placeholder). Verify the component exists before assigning " +
                            "(get_object / GetComponents<Component>() name check).");
                    }

                    // 非公共成员：提示用 PropUtils（原有逻辑）
                    if (ReflectionHelper.HasNonPublicMember(type, memberAccess.MemberName))
                    {
                        throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                            $"Cannot access member '{memberAccess.MemberName}' on {type.Name}. " +
                            $"Use PropUtils.GetProperty/SetProperty for serialized private fields.");
                    }

                    // 公共成员：区分"不存在 / 只读 / 赋值失败"，绝不静默丢弃（此前赋值失败会被吞掉且脚本报成功）
                    var prop = type.GetProperty(memberAccess.MemberName,
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                    var field = type.GetField(memberAccess.MemberName,
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy);

                    if (prop == null && field == null)
                    {
                        throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                            $"Member '{memberAccess.MemberName}' not found on type '{type.Name}'" +
                            BuildMemberSuggestionSuffix(type, memberAccess.MemberName));
                    }
                    if (prop != null && !prop.CanWrite)
                    {
                        throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                            $"Property '{memberAccess.MemberName}' on '{type.Name}' is read-only and cannot be assigned");
                    }
                    throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                        $"Failed to set member '{memberAccess.MemberName}' on '{type.Name}': value type incompatible with member type " +
                        $"({value?.GetType().Name ?? "null"} → {(prop != null ? prop.PropertyType.Name : field?.FieldType.Name)}) or setter threw an exception");
                }
            }
            else
            {
                throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                    $"NullReferenceException: Cannot set member '{memberAccess.MemberName}' on a null object");
            }
        }

        /// <summary>
        /// 索引器写入（容器与下标已求值）。从 AssignValue 因子化。
        /// preEvaluatedOwner:复合赋值/自增路径传入已求值的宿主(obj.Field[i] 的 obj),
        /// 编辑器 SerializedObject 数组写入不再重复求值宿主;普通路径为 null,保持原行为。
        /// </summary>
        private void WriteIndexerValue(object listObj, object indexObj, object? value,
            IndexerExpression indexer, object? preEvaluatedOwner = null, bool valueIsConstant = false)
        {
            if (listObj == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Cannot index into a null reference for assignment");
            }

            if (indexObj == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Index expression evaluated to null for assignment");
            }

            if (listObj is IList list && indexObj is int idx)
            {
                bool assigned = false;
#if UNITY_EDITOR
                // 编辑器非 Play 模式下，obj.Field[index] 形式走 SerializedObject（支持 Undo 和持久化）
                if (!Application.isPlaying && indexer.Target is MemberAccessExpression ma)
                {
                    var owner = preEvaluatedOwner ?? EvaluateExpression(ma.Target);
                    if (owner is UnityEngine.Object uObj)
                    {
                        assigned = PropUtils.TrySetArrayElement(uObj, ma.MemberName, idx, value);
                    }
                }
#endif
                if (!assigned)
                {
                    // 元素绑定与变量声明同一规则（NU-106）：范围内的整型常量、宽化照 C#。
                    // 此前把值直接交给 IList.Set——它只认宽化，byte[] a; a[0] = 1 抛的是裸的
                    // "not a widening conversion / Parameter name: value"
                    // decimal 不在绑定表里（UCMD 的数值面没有它），留给 IList.Set 的既有行为
                    if (value != null)
                    {
                        var elementType = GetElementAccessType(listObj);
                        if (elementType != null && elementType != typeof(decimal) && value.GetType() != elementType)
                        {
                            value = BindElement(value, elementType, valueIsConstant,
                                $"for element {idx} of the collection", indexer.Line, indexer.Column);
                        }
                    }
                    list[idx] = value;
                }
            }
            else if (listObj is IDictionary dict)
            {
                dict[indexObj] = value;
            }
            else
            {
                // 自定义 this[] 反射兜底（不支持/不可写时由其抛出终结错误——
                // 此前这里静默 break，赋值无声消失，脚本报成功）
                WriteCustomIndexerValue(listObj, indexObj, value, indexer);
            }
        }

        /// <summary>
        /// 索引器读取（容器与下标已求值）——与 EvaluateIndexer 的读取语义一致
        /// (bounds 检查/string/字典),供复合赋值/自增在"地址只求值一次"的前提下读旧值。
        /// </summary>
        /// <summary>
        /// 字典缺键显式报错（2026-11-18 DEF-2，run3f S2：43 次赋值写空"零错误成功"）。
        /// 根因：Dictionary&lt;K,V&gt; 的非泛型 IDictionary 显式实现缺键静默返回 null
        /// （泛型 this[K] 才抛 KeyNotFound）——UCMD 恰走非泛型接口，C# 语义被悄悄放宽。
        /// agent 手里的 key 几乎总来自切片/拼接，"差一位"是高频形态，静默 null 即写空。
        /// EvaluateIndexer（普通读）与 ReadIndexerValue（复合赋值/自增的读路径）共用——
        /// 后者此前漏了这份诊断：d["k"] = v 缺键响亮报错而 d["k"] += v 缺键静默写空
        /// （拷贝漂移，2026-11-26 收敛为单一检查）。
        /// </summary>
        private static void ThrowIfDictionaryKeyMissing(IDictionary dict, object index, IndexerExpression indexer)
        {
            if (dict.Contains(index)) return;
            var sample = new List<string>();
            foreach (var k in dict.Keys)
            {
                sample.Add(k?.ToString() ?? "null");
                if (sample.Count >= 5) break;
            }
            var more = dict.Count > 5 ? $" (+{dict.Count - 5} more)" : "";
            throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                $"KeyNotFoundException: key '{index}' not found in dictionary — " +
                $"this is almost always a wrong key (slice off-by-one / typo). Existing keys: " +
                $"{string.Join(", ", sample)}{more}. Read them back first (foreach over the dict, or parseJson the source) if unsure.");
        }

        private static object ReadIndexerValue(object target, object index, IndexerExpression indexer)
        {
            if (target == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Cannot index into a null reference");
            }

            if (index == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Index expression evaluated to null");
            }

            if (target is IList list && index is int idx)
            {
                if (idx < 0 || idx >= list.Count)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the array: {idx}");
                return list[idx];
            }

            if (target is string str && index is int strIdx)
            {
                if (strIdx < 0 || strIdx >= str.Length)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the string: {strIdx}");
                // 返回 System.Char（2026-10 批次二）：此前返回单字符 String，s[0]=='a' 静默 False、
                // (int)s[0]/char.IsDigit(s[0]) 失败。char→数值隐式转换见 TryBuiltinConversion
                return str[strIdx];
            }

            if (target is IDictionary dict)
            {
                ThrowIfDictionaryKeyMissing(dict, index, indexer);
                return dict[index];
            }

            // 自定义 this[] 反射兜底（不支持时由其抛出终结错误）
            return ReadCustomIndexerValue(target, index, indexer);
        }

		/// <summary>
		/// 自定义索引器反射兜底（读侧）：a[i] 的 IList/string/IDictionary 三条 fast path
		/// 未命中后走这里。C# 索引器编译成公共 Item 属性（get_Item/set_Item），
		/// 按键类型选重载（见 ReflectionHelper.FindIndexerProperty）后反射调用 getter。
		/// 动机：Newtonsoft JObject 只实现泛型 IDictionary&lt;string,JToken&gt;、不实现
		/// 非泛型 IDictionary——此前 jObj["key"] 直落 "does not support indexing" 报错。
		/// </summary>
		private static object ReadCustomIndexerValue(object target, object index, IndexerExpression indexer)
        {
            var targetType = target.GetType();
            var indexerProperty = ReflectionHelper.FindIndexerProperty(targetType, index.GetType());
            if (indexerProperty == null || !indexerProperty.CanRead)
            {
                var mismatch = BuildIndexTypeMismatchMessage(target, index, writeSide: false);
                if (mismatch != null)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column, mismatch);

                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    BuildUnsupportedIndexingMessage(targetType, readSide: true));
            }

            RuntimeTypeGuard.ThrowIfMemberReadBlocked(targetType, indexerProperty.Name);

            try
            {
                var key = ReflectionHelper.ConvertValue(index,
                    indexerProperty.GetIndexParameters()[0].ParameterType);
                return indexerProperty.GetValue(target, new[] { key });
            }
            catch (System.Reflection.TargetInvocationException tie)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Indexer on '{targetType.Name}' threw: {tie.InnerException?.Message ?? tie.Message}");
            }
            catch (System.Exception ex)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Failed to read indexer on '{targetType.Name}': {ex.Message}");
            }
        }

		/// <summary>自定义索引器反射兜底（写侧），与读侧对称。</summary>
		private static void WriteCustomIndexerValue(object listObj, object indexObj, object? value,
			IndexerExpression indexer)
        {
            var targetType = listObj.GetType();

            // 值类型索引器赋值：SetValue 写的是装箱副本，改动会静默丢失——显式拒绝
            // （静默无效比报错更糟；整体换 struct 的写法可用）
            if (targetType.IsValueType)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Cannot assign through an indexer on value type '{targetType.Name}': the write would target " +
                    "a boxed copy and be lost. Assign the whole struct instead (var s = holder; s[i] = value; holder = s;).");
            }

            var indexerProperty = ReflectionHelper.FindIndexerProperty(targetType, indexObj.GetType());
            if (indexerProperty == null || !indexerProperty.CanWrite)
            {
                var mismatch = BuildIndexTypeMismatchMessage(listObj, indexObj, writeSide: true);
                if (mismatch != null)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column, mismatch + " The assignment was NOT performed.");

                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    BuildUnsupportedIndexingMessage(targetType, readSide: false) + " The assignment was NOT performed.");
            }

            RuntimeTypeGuard.ThrowIfMemberWriteBlocked(targetType, indexerProperty.Name);

            try
            {
                var key = ReflectionHelper.ConvertValue(indexObj,
                    indexerProperty.GetIndexParameters()[0].ParameterType);
                var convertedValue = ReflectionHelper.ConvertValue(value, indexerProperty.PropertyType);
                indexerProperty.SetValue(listObj, convertedValue, new[] { key });
            }
            catch (System.Reflection.TargetInvocationException tie)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Indexer setter on '{targetType.Name}' threw: {tie.InnerException?.Message ?? tie.Message} " +
                    "The assignment was NOT performed.");
            }
            catch (System.Exception ex)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Failed to write indexer on '{targetType.Name}': {ex.Message} The assignment was NOT performed.");
            }
        }

        /// <summary>索引不可用时的终结错误文案（读/写共用，保持与既有断言子串兼容）。</summary>
        private static string BuildUnsupportedIndexingMessage(Type targetType, bool readSide)
        {
            var verb = readSide ? "indexing" : "indexer assignment";
            return $"Type '{targetType.Name}' does not support {verb} in UCMD " +
                   "(supported: IList/string with int index, IDictionary, single-parameter this[] via reflection; " +
                   "multi-dimensional or multi-argument indexers are not available)";
        }

        /// <summary>
        /// 数组/列表/字符串的下标不是 int 时的定向文案（NU-104）：三条 fast path 只收 int 下标，其余落到
        /// 自定义索引器兜底——找不到 this[] 时终结文案按容器类型描述（"Int32[] does not support
        /// indexing in UCMD"），agent 被引向怀疑数组本身。下标类型才是根因时点名它。写侧排除 string：
        /// s[0] = 'a' 的真实原因是字符串不可变，不是下标类型。不适用时返回 null（调用方保留通用文案）。
        /// </summary>
        private static string? BuildIndexTypeMismatchMessage(object target, object index, bool writeSide)
        {
            if (index is int) return null;
            var isIndexedByInt = target is System.Array || target is IList || (!writeSide && target is string);
            if (!isIndexedByInt) return null;

            var value = index.ToString() ?? "null";
            if (value.Length > 40) value = value.Substring(0, 40) + "...";

            return $"Cannot index '{target.GetType().Name}' with an index of type '{index.GetType().Name}' ({value}) — " +
                   "an array, list or string index must be an int. Cast the index, e.g. x[(int)expr].";
        }

        /// <summary>
        /// 复合赋值(x op= v,脱糖形态 Value=Binary 且 Binary.Left 与 Target 同一节点):
        /// 目标地址(容器/下标/宿主)只求值一次。脱糖求值两次会让 list[i++] += 10 的 i
        /// 自增两次、GetObj().count += 1 调用两次 GetObj——C# 语义是目标只求值一次。
        /// 标识符目标读无副作用,非数值声明走原路径(返回 false);数值声明按 C# 的复合赋值
        /// 规则求值(ComputeNumericCompoundValue)。
        /// </summary>
        private bool TryExecuteCompoundAssignment(Assignment stmt)
        {
            if (stmt.Value is not BinaryExpression binary || !ReferenceEquals(binary.Left, stmt.Target))
                return false;

            switch (stmt.Target)
            {
                case IdentifierExpression ident when _context.ContainsVariable(ident.Name):
                {
                    // 只读的 foreach 迭代变量留给原路径报 CS1654 等价错误
                    var declaredType = _context.GetVariableDeclaredType(ident.Name);
                    if (declaredType == null || !IsNumericPrimitive(declaredType) ||
                        _context.GetVariableBindingKind(ident.Name) == VariableBindingKind.LoopVariable)
                        return false;

                    ExecuteNumericCompoundToVariable(ident, binary, declaredType);
                    return true;
                }
                case IndexerExpression indexer:
                {
                    // obj.Field[i] op= v:宿主求值一次,列表从宿主读
                    object? owner = null;
                    object listObj;
                    if (indexer.Target is MemberAccessExpression ownerMa)
                    {
                        owner = EvaluateExpression(ownerMa.Target);
                        listObj = ReadMemberWithOwner(owner, ownerMa);
                    }
                    else
                    {
                        listObj = EvaluateExpression(indexer.Target);
                    }

                    var indexObj = EvaluateExpression(indexer.Index);
                    var current = ReadIndexerValue(listObj, indexObj, indexer);
                    var elementType = GetElementAccessType(listObj);
                    if (elementType != null && IsNumericPrimitive(elementType))
                    {
                        // 数值元素按 C# 的复合赋值规则（byte[] a; a[0] += 1 合法，a[0] += someIntVar 被拒）
                        var rhs = EvaluateExpression(binary.Right);
                        var numericValue = ComputeNumericCompoundValue(current, binary, elementType, rhs, indexer.Line, indexer.Column);
                        WriteIndexerValue(listObj, indexObj, numericValue, indexer, owner);
                        return true;
                    }
                    var newValue = ComputeCompoundValue(current, binary);
                    WriteIndexerValue(listObj, indexObj, newValue, indexer, owner);
                    return true;
                }
                case MemberAccessExpression member:
                {
                    // struct 数组元素根的复合赋值同样走原地改写（地址只求值一次）
                    if (TryAssignStructArrayElementMember(member, null, binary))
                        return true;
                    AssignMemberChain(member, null, current => ComputeCompoundValue(current, binary));
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// 成员链赋值 a.b.c = v（复合赋值 / 自增传 compute：由叶子成员的当前值算出要写入的新值，
        /// 恰好调用一次）：从链根起逐级求值，链根只求值一次。途中遇到值类型成员（a.b 是 struct）就到了
        /// C# 的分界线——再往里的 .c 改的是求值出来的副本：a.b 是变量（字段、数组元素……）→ C# 允许
        /// 原地修改，这里读副本→改→整体写回；a.b 是属性（返回值）→ C# 是 CS1612 编译错，这里响亮报错
        /// 并给整值替换写法。此前两种都落到"对副本 SetProperty 后静默丢弃"（rt.localPosition.x = 1f
        /// 什么都不发生，任何对象、任何链根都一样），与 struct 数组元素那次修复是同款缺陷，List 根同款处理。
        /// 只有不带"值根"的限定名链（Type.Member、NS.Type.Member、嵌套类型……：链底标识符不是
        /// 变量/内置变量）才整条求值——那些链的类型解析只在整条表达式的求值里有，拆成"根标识符 +
        /// 单个成员"去读会把 UnityEngine.SystemInfo 拆坏（见 <see cref="AssignMemberChainAsWhole"/>）。
        /// 其余一切值根（变量、方法调用、索引器、new……）都逐级走：计算出来的值类型根
        /// （方法/索引器返回的 struct）是临时副本，改它的成员只会改到副本——响亮报错。
        /// </summary>
        private void AssignMemberChain(MemberAccessExpression memberAccess, object? value, Func<object, object>? compute)
        {
            var root = memberAccess;
            while (root.Target is MemberAccessExpression inner) root = inner;
            var variableRoot = root.Target is IdentifierExpression rootIdentifier &&
                (_context.ContainsVariable(rootIdentifier.Name) || _context.BuiltinVariables.ContainsKey(rootIdentifier.Name));
            if (!variableRoot && root.Target is IdentifierExpression)
            {
                AssignMemberChainAsWhole(memberAccess, value, compute);
                return;
            }

            // 成员节点自外（叶子）向内收集；收集完 current 是最内层成员节点，其 Target 即链根
            var nodes = new List<MemberAccessExpression>();
            var current = memberAccess;
            while (current.Target is MemberAccessExpression inner)
            {
                nodes.Add(current);
                current = inner;
            }
            nodes.Add(current);

            var holder = EvaluateExpression(current.Target!);
            if (!variableRoot && holder != null && holder.GetType().IsValueType)
                ThrowStructCopyWrite(nodes[0], holder);
            for (var depth = nodes.Count - 1; depth > 0; depth--)
            {
                var member = nodes[depth];
                var child = ReadMemberWithOwner(holder, member);
                if (child != null && child.GetType().IsValueType)
                {
                    AssignThroughStructMember(holder!, member, child, nodes.GetRange(0, depth), value, compute);
                    return;
                }
                holder = child;
            }

            if (compute != null)
                value = compute(ReadMemberWithOwner(holder, nodes[0]));
            AssignMemberToObject(holder, nodes[0], value!);
        }

        /// <summary>
        /// 原路径：目标表达式整条求值后赋值（只剩不带值根的限定名链）。引用类型的中间成员与逐级求值等价。
        /// </summary>
        private void AssignMemberChainAsWhole(MemberAccessExpression memberAccess, object? value, Func<object, object>? compute)
        {
            var owner = EvaluateExpression(memberAccess.Target);
            if (compute != null)
                value = compute(ReadMemberWithOwner(owner, memberAccess));
            AssignMemberToObject(owner, memberAccess, value!);
        }

        /// <summary>
        /// a.b 是值类型时的 a.b.c = v（remaining 是 b 之外剩余的外层链，含叶子；copy 是 a.b 求值出的副本）。
        /// b 是属性 → CS1612；否则读-改-写回。
        /// </summary>
        private void AssignThroughStructMember(object owner, MemberAccessExpression member, object copy,
            List<MemberAccessExpression> remaining, object? value, Func<object, object>? compute)
        {
            if (IsPropertyMember(owner, member.MemberName))
            {
                throw new ScriptRuntimeException(member.Line, member.Column,
                    $"Cannot modify a member of '{copy.GetType().Name}' through property '{owner.GetType().Name}.{member.MemberName}' — " +
                    "the property returns a COPY of the struct (C#: CS1612), so the write would be silently lost. " +
                    $"Assign the whole value instead: var p = obj.{member.MemberName}; p.member = value; obj.{member.MemberName} = p;");
            }

            if (compute != null)
            {
                var oldVal = ReadMemberChainFromCopy(copy, remaining[^1], remaining.GetRange(0, remaining.Count - 1));
                value = compute(oldVal);
            }
            var modified = ApplyMemberChainToStructCopy(copy, remaining[^1], remaining.GetRange(0, remaining.Count - 1), value!);
            AssignMemberToObject(owner, member, modified);
        }

        /// <summary>计算出来的值类型根上的成员写入：改的是临时副本，按 CS1612 同款报错（不再静默丢弃）。</summary>
        private static void ThrowStructCopyWrite(MemberAccessExpression member, object copy)
        {
            throw new ScriptRuntimeException(member.Line, member.Column,
                $"Cannot modify a member of '{copy.GetType().Name}' — the target expression evaluates to a COPY of the struct "
                + "(C#: CS1612), so the write would be silently lost. " +
                "Read it into a variable, change it, then assign the whole value back to where it came from.");
        }

        /// <summary>
        /// 成员在宿主上是属性（返回值，不是变量）——字段/字典槽等不算。静态根（Type.StaticProp.x、
        /// 嵌套静态链 Type.A.B.x）按对应类型的静态成员查。
        /// </summary>
        private static bool IsPropertyMember(object owner, string memberName)
        {
            if (owner == null) return false;

            Type type;
            var flags = BindingFlags.Public | BindingFlags.Instance;
            if (owner is TypeReference typeRef)
            {
                type = typeRef.Type;
                flags = BindingFlags.Public | BindingFlags.Static;
            }
            else if (owner is StaticMemberReference staticRef)
            {
                // 这一段是类型还是静态成员要到求值时才知道：能确认是公共静态字段的才算变量
                return staticRef.Type.GetField(memberName, BindingFlags.Public | BindingFlags.Static) == null;
            }
            else
            {
                type = owner.GetType();
            }

            try
            {
                return type.GetProperty(memberName, flags) != null;
            }
            catch (AmbiguousMatchException)
            {
                return true;
            }
        }

        /// <summary>
        /// struct 数组元素成员赋值（2026-10 批次二）：arr[i].field = v（含复合赋值/嵌套 .a.b 链）。
        /// 值类型数组索引是变量（C# 合法原地修改）——读元素副本→改成员→写回；此前对副本
        /// SetProperty 后静默丢弃（评测实测 no-op）。List&lt;T&gt; 等索引器根返回副本（C# CS1612）
        /// 保持响亮报错并给整元素替换写法。value 与 binary 二选一（后者为复合赋值形态）。
        /// 返回 false = 非本拦截面（引用类型元素/非索引器根），调用方走原路径。
        /// </summary>
        private bool TryAssignStructArrayElementMember(MemberAccessExpression memberAccess, object? value, BinaryExpression? binary)
        {
            // 收集成员链（外→内）并定位链底
            var chain = new List<MemberAccessExpression>();
            var current = memberAccess;
            while (current.Target is MemberAccessExpression inner)
            {
                chain.Add(current);
                current = inner;
            }
            if (current.Target is not IndexerExpression indexer)
                return false;   // 变量/成员根：装箱引用语义使 SetProperty 原地生效，走老路径

            var container = EvaluateExpression(indexer.Target);
            if (container is not Array array)
            {
                // List<T>/Dictionary 等索引器根：值类型元素的成员赋值 = CS1612（索引器返回副本）
                var containerType = container?.GetType();
                if (containerType != null && containerType.IsGenericType &&
                    containerType.GetGenericArguments() is { Length: 1 } genArgs && genArgs[0].IsValueType)
                {
                    throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                        $"Cannot modify a member of '{genArgs[0].Name}' through {containerType.Name} indexing — " +
                        "the indexer returns a COPY of the struct (C#: CS1612). Assign the whole element instead: " +
                        "var e = list[i]; e.field = value; list[i] = e;");
                }
                return false;   // 引用类型元素/非单泛型参数容器：走老路径（副本即本体）
            }

            var elementType = array.GetType().GetElementType();
            if (elementType == null || !elementType.IsValueType)
                return false;

            // 地址（容器/下标）只求值一次——C# 语义（list[i++] 双求值会自增两次）
            var indexObj = EvaluateExpression(indexer.Index);
            if (indexObj is not int idx)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Array index must be an int, got {indexObj?.GetType().Name ?? "null"}");
            }
            if (idx < 0 || idx >= array.Length)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    $"Index was outside the bounds of the array: {idx}");
            }

            var element = array.GetValue(idx);   // 装箱副本

            if (binary != null)
            {
                // 复合赋值：旧值从副本的成员链读（与写回同一副本，避免二次索引求值）
                var oldVal = ReadMemberChainFromCopy(element, current, chain);
                value = ComputeCompoundValue(oldVal, binary);
            }

            var modified = ApplyMemberChainToStructCopy(element, current, chain, value!);
            array.SetValue(modified, idx);
            return true;
        }

        /// <summary>在装箱副本上按成员链（member=最内层，outerChain=其余外层）赋终值，逐层写回副本。</summary>
        private object ApplyMemberChainToStructCopy(object box, MemberAccessExpression member,
            List<MemberAccessExpression> outerChain, object value)
        {
            if (outerChain.Count == 0)
            {
                AssignMemberToObject(box, member, value);
                return box;
            }
            var child = ReadMemberWithOwner(box, member);
            var newChild = ApplyMemberChainToStructCopy(child, outerChain[^1], outerChain.GetRange(0, outerChain.Count - 1), value);
            AssignMemberToObject(box, member, newChild);
            return box;
        }

        /// <summary>在装箱副本上按成员链读值（复合赋值的旧值来源，与写回同副本）。</summary>
        private object ReadMemberChainFromCopy(object box, MemberAccessExpression member,
            List<MemberAccessExpression> outerChain)
        {
            var value = ReadMemberWithOwner(box, member);
            for (int i = outerChain.Count - 1; i >= 0; i--)
            {
                value = ReadMemberWithOwner(value, outerChain[i]);
            }
            return value;
        }

        /// <summary>复合赋值的旧值→新值:??= 保留短路(旧值非空不求值右值),其余走二元运算核心。</summary>
        private object ComputeCompoundValue(object current, BinaryExpression binary)
        {
            if (binary.Operator == TokenType.QuestionQuestion)
                return current ?? EvaluateExpression(binary.Right);

            var rhs = EvaluateExpression(binary.Right);
            return ApplyBinaryOperator(current, binary.Operator, rhs, binary);
        }

        /// <summary>
        /// 数值的复合赋值（x op= y）按 C# 的规则求值：y 须能按隐式转换规则绑定到 x 的类型（常量表达式
        /// 也算，移位运算除外），x op y 再按常规数值提升计算，结果显式转回 x 的类型、unchecked。
        /// byte b = 255; b += 1 得 0；int i = 1; i += 1.6 被拒（CS0266，csc 实测）——C# 的回转
        /// 只在右操作数本身可隐式转换时成立，不是"运算结果一律转回"。
        /// </summary>
        private object ComputeNumericCompoundValue(object current, BinaryExpression binary, Type targetType,
            object? rhs, int line, int column)
        {
            var isConstant = IsConstantExpression(binary.Right);
            var isShift = binary.Operator == TokenType.ShiftLeft || binary.Operator == TokenType.ShiftRight;
            if (!isShift)
            {
                var binding = TryBindToDeclaredType(rhs, targetType, isConstant, out _);
                if (binding != TypeBinding.Compatible)
                {
                    var head = binding == TypeBinding.ConstantOutOfRange
                        ? $"Constant value '{rhs}' cannot be converted to a '{targetType.Name}' in this compound assignment. "
                        : $"Cannot implicitly convert '{rhs?.GetType().Name ?? "null"}' to '{targetType.Name}' in this compound assignment. ";
                    throw new ScriptRuntimeException(line, column,
                        head + ConversionGuidance(binding, rhs, targetType, isConstant, $"({targetType.Name})value"));
                }
            }

            var result = ApplyBinaryOperator(current, binary.Operator, rhs, binary);
            return result == null || result.GetType() == targetType
                ? result!
                : ConvertNumericUnchecked(result, targetType);
        }

        /// <summary>数值变量的复合赋值（x op= y）：按 C# 规则算出新值并写回，返回写回的值。</summary>
        private object ExecuteNumericCompoundToVariable(IdentifierExpression ident, BinaryExpression binary, Type declaredType)
        {
            var current = EvaluateExpression(ident);
            var rhs = EvaluateExpression(binary.Right);
            var newValue = ComputeNumericCompoundValue(current, binary, declaredType, rhs, ident.Line, ident.Column);
            _context.SetVariable(ident.Name, newValue);
            return newValue;
        }

        /// <summary>变量绑定失败的完整文案（赋值位；声明位有自己的句式）。</summary>
        private string DescribeVariableBindingFailure(TypeBinding binding, object? value, Type declaredType,
            bool valueIsConstant, string variableName)
        {
            // 措辞按绑定来源分形（2026-10 var 语义收紧）：Initializer 绑定不止来自 var 初始化
            //（还有 catch 参数、foreach var 形态），文案不能只说 "var x = ..."——统一表述为"按运行时值绑定"
            var bindingNote =
                _context.GetVariableBindingKind(variableName) == VariableBindingKind.Initializer
                    ? $"Variable '{variableName}' currently holds '{declaredType.Name}' " +
                      "(bound by its runtime value — var, foreach and catch parameters " +
                      "follow the value's runtime type, same rule as C# var). Convert " +
                      "explicitly (cast / int.Parse / .ToString()) or use a separate variable."
                    : $"Variable '{variableName}' was declared with explicit type.";
            var head = binding == TypeBinding.ConstantOutOfRange
                ? $"Constant value '{value}' cannot be converted to a '{declaredType.Name}'. "
                : $"Cannot implicitly convert '{value?.GetType().Name ?? "null"}' to '{declaredType.Name}'. ";
            return head + bindingNote + " " +
                   ConversionGuidance(binding, value, declaredType, valueIsConstant, $"({declaredType.Name})value");
        }

        /// <summary>
        /// 静态成员赋值（Type.StaticField / Type.StaticProp）。
        /// 找不到可写的静态字段/属性时抛出异常——绝不静默失败。
        /// </summary>
        private static void SetStaticMember(Type type, string memberName, object value, int line, int column)
        {
            // 挂点 4:被拦类型的静态属性写(2026-10 P0-2)——Environment.ExitCode/CurrentDirectory 等
            RuntimeTypeGuard.ThrowIfMemberWriteBlocked(type, memberName);

            var prop = type.GetProperty(memberName,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            var field = type.GetField(memberName,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);

            // 委托封禁(2026-10-24 第八轮补洞):静态成员写与实例写同一把尺。ScriptLambda
            // 经 ConvertValue 可铸成白名单家族的委托适配器——写入宿主静态字段/事件即
            // "把脚本 lambda 存进宿主回调槽"(第八轮实弹:UslEditorHooks.ScriptFinished
            // 植入死 lambda,宿主后续 Invoke 抛异常打断宿主流)。成员本身是委托类型,
            // 或值已是真委托,一律拒绝
            var memberType = prop?.PropertyType ?? field?.FieldType;
            if ((memberType != null && typeof(Delegate).IsAssignableFrom(memberType)) || value is Delegate)
                throw new ScriptRuntimeException(RuntimeTypeGuard.DelegateValueBlockedMessage(
                    "Storing into a static member",
                    "Host callback slots (static events/fields) must not hold script lambdas — they would be " +
                    "invoked outside the script's lifetime. Keep the value in a script variable if you only " +
                    "need to inspect it."));

            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(null, ReflectionHelper.ConvertValue(value, prop.PropertyType));
                return;
            }

            if (field != null && !field.IsInitOnly && !field.IsLiteral)
            {
                field.SetValue(null, ReflectionHelper.ConvertValue(value, field.FieldType));
                return;
            }

            throw new ScriptRuntimeException(line, column,
                $"Cannot set static member '{memberName}' on type '{type.Name}': no writable static field or property found.");
        }

        protected bool IsTruthy(object value)
            => Truthiness(value);

        /// <summary>
        /// 条件位置的完整 truthiness 规则（2026-08 扩展，原为"仅 bool/null/Unity 对象"）：
        /// bool → 本身；null → false；Unity 对象 → 假 null 检查；string → 非空；
        /// 数值 → 非 0；集合 → 有元素；其余非 null 对象 → true。
        /// 这是对 C# 的有意放松（C# 仅 Unity 对象等有 implicit operator bool 的类型支持 if (x)），
        /// 动机是 LLM 高频写 if (str)/if (list)/if (count)——见 CSharpCompatibility.md §5。
        /// </summary>
        private static bool Truthiness(object value)
        {
            if (value is bool b) return b;
            if (value == null) return false;

            // Unity 对象：走 Unity 重载的 ==（假 null 检查，含已销毁）
            if (value is UnityEngine.Object unityObj)
                return unityObj != null;

            if (value is string str) return str.Length > 0;

            // 数值：非 0 为真（Python/JS 语义；C# 不允许）
            if (value.GetType().IsPrimitive && value is IConvertible)
                return System.Convert.ToDouble(value) != 0d;

            // 集合：有元素为真
            if (value is System.Collections.ICollection col) return col.Count > 0;
            if (value is System.Collections.IEnumerable enumerable)
                return enumerable.GetEnumerator().MoveNext();

            // 其余对象：非 null 即真
            return true;
        }

        /// <summary>
        /// 条件求值（if/while/for/三元/&amp;&amp;/||/!）统一入口。
        /// 2026-08 起为完整 truthiness（见 Truthiness）——不再对非 bool 抛异常。
        /// line/column 参数保留以兼容调用方签名（truthiness 全域有定义，无异常路径）。
        /// </summary>
        protected bool RequireBool(object value, int line, int column, string context = "condition")
        {
            return Truthiness(value);
        }

        /// <summary>
        /// Unity 对象的相等性比较，处理 Unity 的特殊 null 检查逻辑
        /// </summary>
        private bool UnityEquals(object? left, object? right)
        {
            // 两者都是 null（包括 Unity 的"假 null"）
            if (left is UnityEngine.Object leftUnity && right is UnityEngine.Object rightUnity)
            {
                // 使用 Unity 的 == 运算符
                return leftUnity == rightUnity;
            }

            // 左边是 Unity 对象，右边是 null
            if (left is UnityEngine.Object leftObj)
            {
                // 使用 Unity 的 == 运算符处理 null 比较
                if (right == null)
                {
                    return leftObj == null;
                }

                return leftObj == right as UnityEngine.Object;
            }

            // 右边是 Unity 对象，左边是 null
            if (right is UnityEngine.Object rightObj)
            {
                if (left == null)
                {
                    return rightObj == null;
                }

                return rightObj == left as UnityEngine.Object;
            }

            // Unity 值类型向量的 == 是近似比较(Vector3 按 sqrMagnitude ~1e-5 容差,
            // Quaternion 按 dot 容差):落到下方精确 Equals 会让
            // transform.position == Vector3.zero 在 1e-7 量级的值上 UCMD=false、C#=true
            if (left is Vector3 v3l && right is Vector3 v3r) return v3l == v3r;
            if (left is Vector2 v2l && right is Vector2 v2r) return v2l == v2r;
            if (left is Vector4 v4l && right is Vector4 v4r) return v4l == v4r;
            if (left is Quaternion ql && right is Quaternion qr) return ql == qr;

            // 数值跨类型比较（2026-09 转换批次）：C# 中 32f == 32 为 true（数值提升），
            // 而装箱值的 Equals 按精确类型比较会得到 false——反射返回 float/int 混合值
            // 与字面量比较时会意外失败（如 Mathf.Max(int, LayerMask) 选中 float 重载后 == 32）
            if (IsNumericValue(left) && IsNumericValue(right))
            {
                return NumericEquals(left!, right!); // 合约：两侧均为数值（非 null）
            }

            // 枚举与数值比较（2026-09 hex 批次）：C# 编译器直接拒绝 enum == int，
            // UCMD 按 binder 已有的宽松枚举规则（枚举形参可收 int，见 ConvertValue 枚举分支）
            // 取底层值做数值比较——否则 layer/flags 场景里 myEnum == 0x9 会静默 false，
            // 与 §16.4 数值提升是同一类"装箱精确类型"陷阱。
            if (left != null && right != null)
            {
                var leftIsEnum = left.GetType().IsEnum;
                var rightIsEnum = right.GetType().IsEnum;
                if (leftIsEnum != rightIsEnum)
                {
                    var enumSide = leftIsEnum ? left : right;
                    var numSide = leftIsEnum ? right : left;
                    if (IsNumericValue(numSide))
                    {
                        var unwrapped = Convert.ChangeType(enumSide, Enum.GetUnderlyingType(enumSide.GetType()));
                        return NumericEquals(unwrapped, numSide);
                    }
                }
            }

            // 非 Unity 对象使用标准比较
            return Equals(left, right);
        }

        /// <summary>相等比较（UnityEquals）用的数值族判定——与算术/关系运算的 <see cref="IsNumber"/>
        /// 是同一集合（int/long/short/byte/uint 系/float/double/decimal/char），转发唯一实现：
        /// 两者曾各写一份 12 型枚举，数值语义修复只会落到其中一份，同一操作数两种判定。
        /// char 参与数值比较(2026-10 批次五):C# 的 char == 整数按数值比较为 true,
        /// 装箱 Equals 按类型比较会静默得 false。null 不是数值，返回 false。</summary>
        private static bool IsNumericValue(object? value) => value != null && IsNumber(value);

        /// <summary>
        /// 按 C# 数值提升语义比较：任一 double/decimal → double；任一 float → float；
        /// 任一 ulong → ulong（hex 批次：0xFFFFFFFFFFFFFFFF 超出 long，走 ToInt64 会溢出抛错）；
        /// 其余整数族 → long。调用方须已确认两侧均为数值（IsNumericValue）。
        /// </summary>
        private static bool NumericEquals(object left, object right)
        {
            if (left is double || right is double || left is decimal || right is decimal)
                return Convert.ToDouble(left) == Convert.ToDouble(right);
            if (left is float || right is float)
                return Convert.ToSingle(left) == Convert.ToSingle(right);
            if (left is ulong || right is ulong)
                return Convert.ToUInt64(left) == Convert.ToUInt64(right);
            return Convert.ToInt64(left) == Convert.ToInt64(right);
        }

        protected int ToInt(object value)
        {
            if (value is int i) return i;
            if (value is float f) return (int)f;
            // 全数值族正确折算(2026-10 批次五):此前 byte/short/char 等静默折 0,
            // 是 Color32 分量参与算术/比较全部出错的根因
            if (value is double d) return (int)d;
            if (value is long l) return (int)l;
            if (value is ulong ul) return unchecked((int)ul);
            if (value is byte b) return b;
            if (value is sbyte sb) return sb;
            if (value is short s) return s;
            if (value is ushort us) return us;
            if (value is uint ui) return unchecked((int)ui);
            if (value is char c) return c;
            if (value is decimal m) return (int)m;
            return 0;
        }

        protected float ToFloat(object value)
        {
            if (value is float f) return f;
            if (value is double d) return (float)d;
            if (value is long l) return l;
            if (value is ulong ul) return ul;
            if (value is int i) return i;
            if (value is char c) return c;   // Convert.ToSingle(char) 会抛,显式转
            if (value is byte || value is sbyte || value is short || value is ushort ||
                value is uint || value is decimal)
                return Convert.ToSingle(value);
            return 0f;
        }

        /// <summary>double 折算（2026-09 float-literal 批次：无后缀小数字面量改为 double）。</summary>
        protected double ToDouble(object value)
        {
            if (value is double d) return d;
            if (value is float f) return f;
            if (value is long l) return l;
            if (value is ulong ul) return ul;
            if (value is int i) return i;
            if (value is char c) return c;   // Convert.ToDouble(char) 会抛,显式转
            if (value is byte || value is sbyte || value is short || value is ushort ||
                value is uint || value is decimal)
                return Convert.ToDouble(value);
            return 0d;
        }

        /// <summary>long 折算（2026-09 hex 批次：大十六进制字面量参与算术）。</summary>
        protected long ToLong(object value)
        {
            if (value is long l) return l;
            if (value is int i) return i;
            if (value is char c) return c;
            if (value is byte || value is sbyte || value is short || value is ushort ||
                value is uint || value is ulong || value is decimal)
                return Convert.ToInt64(value);
            return 0L;
        }

        /// <summary>ulong 折算（2026-09 hex 批次）。</summary>
        protected ulong ToULong(object value)
        {
            if (value is ulong ul) return ul;
            if (value is int i && i >= 0) return (ulong)i;
            if (value is long l && l >= 0) return (ulong)l;
            if (value is char c) return c;
            if ((value is byte || value is sbyte || value is short || value is ushort ||
                 value is uint || value is decimal) && Convert.ToInt64(value) >= 0)
                return Convert.ToUInt64(value);
            return 0UL;
        }

        /// <summary>要求值为数值类型，否则抛出异常</summary>
        protected void RequireNumber(object value, int line, int column, string context)
        {
            if (IsNumber(value)) return;
            var typeName = value?.GetType().Name ?? "null";
            throw new ScriptRuntimeException(line, column,
                $"Cannot apply operator to '{typeName}' in {context}");
        }

        /// <summary>
        /// 算术/关系运算的数值判定(2026-10 批次五扩为全族):
        /// 此前只认 int/float/double/long/ulong,byte/short/char 参与比较会报错
        /// ("Cannot apply operator to 'Byte'")而 == 却放行——同一操作数两种判定。
        /// 位运算的更宽判定见 <see cref="IsIntegerLike"/>。
        /// </summary>
        protected static bool IsNumber(object value)
        {
            return value is int || value is float || value is double || value is long || value is ulong ||
                   value is byte || value is sbyte || value is short || value is ushort ||
                   value is uint || value is char || value is decimal;
        }

        /// <summary>
        /// 整数族判定（2026-09 位运算批次）：int/long/short/byte/uint/ulong/ushort/sbyte/char。
        /// IsNumber 只认 int/float（既有语义不动），位运算单独用这个更宽的判定。
        /// </summary>
        protected static bool IsIntegerLike(object value)
        {
            return value is int || value is long || value is short || value is byte ||
                   value is uint || value is ulong || value is ushort || value is sbyte ||
                   value is char;
        }

        protected static bool IsVector(object value)
        {
            return value is Vector2 || value is Vector3 || value is Vector4;
        }

        /// <summary>脚本值绑定到声明类型的结果（声明位 / 赋值位 / foreach 元素 / 数组元素共用）。</summary>
        private enum TypeBinding
        {
            Compatible,
            /// <summary>C# 里也没有对应的隐式转换（或值不是常量表达式，够不上常量规则）</summary>
            NotConvertible,
            /// <summary>常量表达式本身越界（C# CS0031）</summary>
            ConstantOutOfRange,
        }

        /// <summary>
        /// C# 允许 int 常量表达式隐式转入的整型（常量表达式隐式转换）。char 不在其列——
        /// char c = 65 报 CS0266（csc 实测），UCMD 拒绝它是对的。
        /// </summary>
        private static readonly Dictionary<Type, string> IntegralConstantTargets = new()
        {
            [typeof(sbyte)] = "-128..127",
            [typeof(byte)] = "0..255",
            [typeof(short)] = "-32768..32767",
            [typeof(ushort)] = "0..65535",
            [typeof(uint)] = "0..4294967295",
            [typeof(ulong)] = "0..18446744073709551615",
        };

        private static bool IsNumericPrimitive(Type type) => Type.GetTypeCode(type) switch
        {
            TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
                or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Char => !type.IsEnum,
            _ => false,
        };

        private static bool IsIntegral(Type type) => Type.GetTypeCode(type) switch
        {
            TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
                or TypeCode.Int64 or TypeCode.UInt64 => !type.IsEnum,
            _ => false,
        };

        /// <summary>
        /// C# 的隐式数值转换表（decimal 不在 UCMD 的数值面里，略）。枚举一律按"无隐式转换"处理，
        /// 保持此前的行为（同枚举类型的值由 IsAssignableFrom 分支放行）。
        /// </summary>
        private static bool HasImplicitNumericConversion(Type from, Type to)
        {
            if (!IsNumericPrimitive(from) || !IsNumericPrimitive(to)) return false;
            var t = Type.GetTypeCode(to);
            switch (Type.GetTypeCode(from))
            {
                case TypeCode.SByte: return t == TypeCode.Int16 || t == TypeCode.Int32 || t == TypeCode.Int64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Byte: return t == TypeCode.Int16 || t == TypeCode.UInt16 || t == TypeCode.Int32 || t == TypeCode.UInt32 || t == TypeCode.Int64 || t == TypeCode.UInt64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Int16: return t == TypeCode.Int32 || t == TypeCode.Int64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.UInt16: return t == TypeCode.Int32 || t == TypeCode.UInt32 || t == TypeCode.Int64 || t == TypeCode.UInt64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Int32: return t == TypeCode.Int64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.UInt32: return t == TypeCode.Int64 || t == TypeCode.UInt64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Int64: return t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.UInt64: return t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Char: return t == TypeCode.UInt16 || t == TypeCode.Int32 || t == TypeCode.UInt32 || t == TypeCode.Int64 || t == TypeCode.UInt64 || t == TypeCode.Single || t == TypeCode.Double;
                case TypeCode.Single: return t == TypeCode.Double;
                default: return false;
            }
        }

        /// <summary>
        /// 值能否按 C# 的隐式转换规则绑定到声明的类型；能则给出绑定后的值。
        /// 此前这里只回答"兼容与否"（IsTypeCompatible），兼容时原值落槽——float f = 1 通过了检查，
        /// 变量里存的却是 Int32，f / 2 整除得 0、long l = 2147483647; l + 1 回绕（C# 是 0.5 / 2147483648）。
        /// 现在兼容即转换（NU-112）：宽化按上表物化；C# 的常量表达式隐式转换也认——范围内的 int 常量
        /// 可绑定到窄整型（NU-106），越界单独报出。复合赋值（x op= y）不在这里处理：C# 的回转规则
        /// 要求先看右操作数，见 ComputeNumericCompoundValue。
        /// </summary>
        private static TypeBinding TryBindToDeclaredType(object? value, Type declaredType, bool valueIsConstant,
            out object? bound)
        {
            bound = value;
            if (value == null)
            {
                return declaredType.IsValueType && Nullable.GetUnderlyingType(declaredType) == null
                    ? TypeBinding.NotConvertible
                    : TypeBinding.Compatible;
            }

            var valueType = value.GetType();
            if (valueType == declaredType || declaredType.IsAssignableFrom(valueType))
                return TypeBinding.Compatible;

            if (HasImplicitNumericConversion(valueType, declaredType))
            {
                bound = Convert.ChangeType(value, declaredType, CultureInfo.InvariantCulture);
                return TypeBinding.Compatible;
            }

            if (valueIsConstant)
            {
                if (value is int intConst && IntegralConstantTargets.ContainsKey(declaredType))
                {
                    if (intConst < 0 && Type.GetTypeCode(declaredType) != TypeCode.SByte && Type.GetTypeCode(declaredType) != TypeCode.Int16)
                        return TypeBinding.ConstantOutOfRange;
                    try
                    {
                        bound = Convert.ChangeType(intConst, declaredType, CultureInfo.InvariantCulture);
                        return TypeBinding.Compatible;
                    }
                    catch (OverflowException)
                    {
                        return TypeBinding.ConstantOutOfRange;
                    }
                }

                // long 常量 → ulong：C# 只要求非负
                if (value is long longConst && declaredType == typeof(ulong))
                {
                    if (longConst < 0) return TypeBinding.ConstantOutOfRange;
                    bound = (ulong)longConst;
                    return TypeBinding.Compatible;
                }
            }

            return TypeBinding.NotConvertible;
        }

        /// <summary>
        /// 复合赋值的回转：浮点→整型截断（C# 的显式数值转换语义，不是 Convert 的四舍六入五取偶——
        /// int i = 1; i += 1.6 在 C# 得 2），整型之间 unchecked 回绕（Convert.ChangeType 对越界会抛）。
        /// </summary>
        private static object ConvertNumericUnchecked(object value, Type to)
        {
            unchecked
            {
                switch (Type.GetTypeCode(to))
                {
                    case TypeCode.SByte: return (sbyte)TruncateToInt64(value);
                    case TypeCode.Byte: return (byte)TruncateToInt64(value);
                    case TypeCode.Int16: return (short)TruncateToInt64(value);
                    case TypeCode.UInt16: return (ushort)TruncateToInt64(value);
                    case TypeCode.Int32: return (int)TruncateToInt64(value);
                    case TypeCode.UInt32: return (uint)TruncateToInt64(value);
                    case TypeCode.Int64: return TruncateToInt64(value);
                    case TypeCode.UInt64: return (ulong)TruncateToInt64(value);
                    case TypeCode.Single: return Convert.ToSingle(value, CultureInfo.InvariantCulture);
                    case TypeCode.Double: return Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    default: return Convert.ChangeType(value, to, CultureInfo.InvariantCulture);
                }
            }
        }

        private static long TruncateToInt64(object value) => value switch
        {
            double d => (long)d,
            float f => (long)f,
            ulong ul => (long)ul,
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
        };

        /// <summary>
        /// 表达式是否为编译期可知的整型常量（C# 常量表达式隐式转换的适用面）：整数字面量及其负号 /
        /// 按位取反 / 括号 / 算术与位运算组合 / 数值 cast。标识符、成员、方法调用一律不算——
        /// 即使运行时值恰好是 int（C# 对 byte b = x 的 x 同样要求常量）。
        /// </summary>
        private static bool IsConstantExpression(Expression? node)
        {
            switch (node)
            {
                case null:
                    return false;
                case LiteralExpression literal:
                    return literal.Type == LiteralType.Integer;
                case ParenthesizedExpression paren:
                    return IsConstantExpression(paren.Expression);
                case UnaryExpression unary:
                    return unary.Operator != TokenType.Bang && IsConstantExpression(unary.Operand);
                case CastExpression cast:
                    return IsConstantExpression(cast.Expression);
                case BinaryExpression binary:
                    // 运算符不限：结果不是 int 时由 TryBindToDeclaredType 按值的类型过滤
                    return IsConstantExpression(binary.Left) && IsConstantExpression(binary.Right);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 绑定失败的指引（接在 "Cannot implicitly convert …" 之后）。错误码按 C# 的实际判罚引用
        /// （csc 实测）：非数值 CS0029，数值窄化 CS0266，double → float 的字面量 CS0664，常量越界 CS0031。
        /// 此前数值窄化一律写 CS0029，且对 byte b = 2 这类 C# 接受的写法也声称 "C# rejects this"。
        /// </summary>
        private static string ConversionGuidance(TypeBinding binding, object? value, Type declaredType,
            bool valueIsConstant, string castExpression)
        {
            if (binding == TypeBinding.ConstantOutOfRange)
            {
                var range = IntegralConstantTargets.TryGetValue(declaredType, out var r) ? r : "non-negative";
                return $"The valid range is {range}. (C# rejects this too — CS0031.)";
            }

            var from = value?.GetType() ?? typeof(object);
            if (!IsNumericPrimitive(from) || !IsNumericPrimitive(declaredType))
            {
                return $"Cast explicitly if intended: {castExpression}. (C# rejects this at compile time — CS0029.)";
            }

            if (from == typeof(double) && declaredType == typeof(float))
            {
                return "Write the literal with the f suffix (1.5f) or cast the value: (float)value. " +
                       "(C# rejects this too — CS0664 for literals, CS0266 otherwise.)";
            }

            // 只有"int 值 → 窄整型"才谈得上常量规则；double / long → 窄整型在 C# 里没有隐式转换
            if (IntegralConstantTargets.ContainsKey(declaredType) && value is int)
            {
                return valueIsConstant
                    ? $"C# has no implicit conversion for this pair — cast explicitly: {castExpression}. (C# rejects this too — CS0266.)"
                    : "C# converts an int constant to this type implicitly only when it is a constant expression in range " +
                      $"(byte b = 2; compiles); otherwise cast explicitly: {castExpression}. (C# rejects this too — CS0266.)";
            }

            return $"No implicit numeric conversion exists in C# either — cast explicitly if intended: {castExpression}. " +
                   "(C# rejects this too — CS0266.)";
        }

        /// <summary>
        /// 绑定失败的完整文案。context 形如 "in declaration of 'b'" / "for element 0 of the collection"。
        /// </summary>
        private static string DescribeBindingFailure(TypeBinding binding, object? value, Type declaredType,
            bool valueIsConstant, string context)
        {
            var from = value?.GetType() ?? typeof(object);
            var head = binding == TypeBinding.ConstantOutOfRange
                ? $"Constant value '{value}' cannot be converted to a '{declaredType.Name}' {context}. "
                : $"Cannot implicitly convert '{from.Name}' to '{declaredType.Name}' {context}. ";
            return head + ConversionGuidance(binding, value, declaredType, valueIsConstant, $"({declaredType.Name})value");
        }

        /// <summary>按元素类型绑定并在失败时抛出（数组 / 列表元素写入用）。</summary>
        private static object BindElement(object value, Type elementType, bool valueIsConstant,
            string context, int line, int column)
        {
            var binding = TryBindToDeclaredType(value, elementType, valueIsConstant, out var bound);
            if (binding != TypeBinding.Compatible)
            {
                throw new ScriptRuntimeException(line, column,
                    DescribeBindingFailure(binding, value, elementType, valueIsConstant, context));
            }
            return bound!;
        }

        /// <summary>数组 / IList&lt;T&gt; 的元素访问类型（元素绑定用；其它容器返回 null）。</summary>
        private static Type? GetElementAccessType(object list)
        {
            if (list is Array array) return array.GetType().GetElementType();
            foreach (var iface in list.GetType().GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                    return iface.GetGenericArguments()[0];
            }
            return null;
        }

        /// <summary>
        /// 运算符名称映射：TokenType → .NET 运算符重载方法名
        /// </summary>
        private static readonly Dictionary<TokenType, string> OperatorMethodNames = new Dictionary<TokenType, string>
        {
            { TokenType.Plus, "op_Addition" },
            { TokenType.Minus, "op_Subtraction" },
            { TokenType.Asterisk, "op_Multiply" },
            { TokenType.Slash, "op_Division" },
            { TokenType.Pipe, "op_BitwiseOr" },
            { TokenType.Ampersand, "op_BitwiseAnd" },
            { TokenType.Caret, "op_ExclusiveOr" },
        };

        /// <summary>
        /// 尝试通过反射调用运算符重载（如 Vector3 + Vector3）
        /// </summary>
        /// <returns>运算结果，如果不支持该运算符重载则返回 null</returns>
        protected static object? TryInvokeOperatorOverload(TokenType op, object? left, object? right)
        {
            if (left == null || right == null) return null;
            if (!OperatorMethodNames.TryGetValue(op, out var methodName)) return null;

            var leftType = left.GetType();
            var rightType = right.GetType();

            // 优先在左操作数类型上查找运算符重载
            var method = leftType.GetMethod(methodName,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                null,
                new[] { leftType, rightType },
                null);

            // 左操作数上找不到，尝试右操作数类型
            if (method == null && leftType != rightType)
            {
                method = rightType.GetMethod(methodName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                    null,
                    new[] { leftType, rightType },
                    null);
            }

            return method?.Invoke(null, new[] { left, right });
        }

        protected string GetGameObjectPath(GameObject go)
        {
            if (go == null) return string.Empty;

            var path = go.name;
            var current = go.transform.parent;

            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        #endregion
        
        #region Helper Methods for MemberAccess

        /// <summary>
        /// 获取成员访问表达式的完整路径（如 "UnityEditor.EditorApplication"）
        /// </summary>
        private static string GetMemberAccessFullPath(MemberAccessExpression memberAccess)
        {
            var parts = new List<string>();
            CollectMemberAccessPath(memberAccess, parts);
            return string.Join(".", parts);
        }

        /// <summary>
        /// 递归收集成员访问路径的各个部分
        /// </summary>
        private static void CollectMemberAccessPath(Expression expr, List<string> parts)
        {
            switch (expr)
            {
                case MemberAccessExpression member:
                    CollectMemberAccessPath(member.Target, parts);
                    parts.Add(member.MemberName);
                    break;
                case IdentifierExpression ident:
                    parts.Add(ident.Name);
                    break;
            }
        }

        /// <summary>
        /// 获取成员访问表达式的第一个标识符名称
        /// </summary>
        private static string GetMemberAccessFirstIdentifier(MemberAccessExpression memberAccess)
        {
            var current = memberAccess.Target;
            while (current is MemberAccessExpression nested)
            {
                current = nested.Target;
            }
            return current is IdentifierExpression ident ? ident.Name : memberAccess.MemberName;
        }

        #endregion
    }
}