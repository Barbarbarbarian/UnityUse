#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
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
        /// 赋值操作
        /// </summary>
        protected void AssignValue(Expression target, object value)
        {
            // 委托封禁（2026-10）：对象成员/索引器写拒绝真委托值——事件订阅等会把未检查
            // 代码延迟到沙盒外执行。脚本变量赋值（ScriptLambda 令牌/惰性值留在脚本侧）不受限
            if (value is Delegate && !(target is IdentifierExpression))
                throw new ScriptRuntimeException(target.Line, target.Column,
                    RuntimeTypeGuard.DelegateValueBlockedMessage("Storing into an object member",
                        "Event subscriptions would defer unchecked code past the sandbox. Keep the value in a " +
                        "script variable if you only need to inspect it (f.Method)."));

            switch (target)
            {
                case IdentifierExpression ident:
                    // 变量赋值 - 变量必须已声明
                    if (_context.ContainsVariable(ident.Name))
                    {
                        // 显式类型声明：检查类型兼容性。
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
                        else if (declaredType != null && !IsTypeCompatible(value, declaredType))
                        {
                            var valueType = value?.GetType().Name ?? "null";
                            // 措辞按绑定来源分形（2026-10 var 语义收紧）：Initializer 绑定不止
                            // 来自 var 初始化（还有 catch 参数、foreach var 形态），文案不能只
                            // 说 "var x = ..."——统一表述为"按运行时值绑定"
                            var bindingNote =
                                _context.GetVariableBindingKind(ident.Name) == VariableBindingKind.Initializer
                                    ? $"Variable '{ident.Name}' currently holds '{declaredType.Name}' " +
                                      "(bound by its runtime value — var, foreach and catch parameters " +
                                      "follow the value's runtime type, same rule as C# var). Convert " +
                                      "explicitly (cast / int.Parse / .ToString()) or use a separate variable."
                                    : $"Variable '{ident.Name}' was declared with explicit type.";
                            throw new ScriptRuntimeException(ident.Line, ident.Column,
                                $"Cannot implicitly convert '{valueType}' to '{declaredType.Name}'. {bindingNote}");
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
                    AssignMemberToObject(EvaluateExpression(memberAccess.Target), memberAccess, value);
                    break;

                case IndexerExpression indexer:
                    WriteIndexerValue(EvaluateExpression(indexer.Target), EvaluateExpression(indexer.Index),
                        value, indexer);
                    break;

                default:
                    throw new ScriptRuntimeException(target.Line, target.Column,
                        "Invalid assignment target");
            }
        }

        /// <summary>
        /// 成员写入（owner 已求值）。从 AssignValue 因子化:复合赋值/自增需要 owner 只求值一次,
        /// 写侧不再重复求值目标链。行为与原分支完全一致(静态成员/SerializedObject/反射三分诊断)。
        /// </summary>
        private void AssignMemberToObject(object targetObj, MemberAccessExpression memberAccess, object value)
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
                if (!memberSet)
                    memberSet = ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);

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
            IndexerExpression indexer, object? preEvaluatedOwner = null)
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
                    list[idx] = value;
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
        /// 标识符目标读无副作用,走原路径(返回 false)。
        /// </summary>
        private bool TryExecuteCompoundAssignment(Assignment stmt)
        {
            if (stmt.Value is not BinaryExpression binary || !ReferenceEquals(binary.Left, stmt.Target))
                return false;

            switch (stmt.Target)
            {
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
                    var newValue = ComputeCompoundValue(current, binary);
                    WriteIndexerValue(listObj, indexObj, newValue, indexer, owner);
                    return true;
                }
                case MemberAccessExpression member:
                {
                    // struct 数组元素根的复合赋值同样走原地改写（地址只求值一次）
                    if (TryAssignStructArrayElementMember(member, null, binary))
                        return true;
                    var ownerObj = EvaluateExpression(member.Target);
                    var current = ReadMemberWithOwner(ownerObj, member);
                    var newValue = ComputeCompoundValue(current, binary);
                    AssignMemberToObject(ownerObj, member, newValue);
                    return true;
                }
                default:
                    return false;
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

        /// <summary>
        /// 检查值是否与声明的类型兼容
        /// </summary>
        private static bool IsTypeCompatible(object? value, Type declaredType)
        {
            if (value == null)
            {
                // null 可以赋给引用类型
                return !declaredType.IsValueType || Nullable.GetUnderlyingType(declaredType) != null;
            }

            var valueType = value.GetType();

            // 完全匹配
            if (valueType == declaredType)
                return true;

            // 子类 → 父类
            if (declaredType.IsAssignableFrom(valueType))
                return true;

            // 数值宽化：int → long → float → double
            if (declaredType == typeof(long) && valueType == typeof(int))
                return true;
            if (declaredType == typeof(float) && (valueType == typeof(int) || valueType == typeof(long)))
                return true;
            if (declaredType == typeof(double) && (valueType == typeof(int) || valueType == typeof(long) || valueType == typeof(float)))
                return true;

            return false;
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