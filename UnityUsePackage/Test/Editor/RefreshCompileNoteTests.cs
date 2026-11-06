#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor.Utils;

namespace UnityUse.Test
{
    /// <summary>
    /// refresh_assets 编译裁决组装的单测（2026-10-31 误判事故）：状态优先级（failed &gt; stale &gt;
    /// never &gt; up_to_date）、四变体的 note 内容、后台诊断只挂"编译尚未发生"的两态（stale/never，
    /// 失败态编译已跑过与焦点无关）、mtime 局限披露句、长错误截断与单行化。事实采集
    /// （FindStaleAssemblies / 台账 / dll 存在性扫描）由活编辑器验收覆盖——这里只锁纯函数。
    /// </summary>
    [TestFixture]
    public class RefreshCompileNoteTests
    {
        private static RefreshCompileNote.FailedCompile Failed(string name, int count, string firstError) =>
            new() { Assembly = name, ErrorCount = count, FirstError = firstError };

        [Test]
        public void UpToDate_PreState_CarriesDllTimeAndUnimportedCaveat()
        {
            var v = RefreshCompileNote.Compose(null, null, null, editorFocused: true, newestDllMtime: "2026-10-31 02:21:06");
            Assert.AreEqual(RefreshCompileNote.StateUpToDate, v.state);
            StringAssert.Contains("nothing to compile", v.note);
            StringAssert.Contains("02:21:06", v.note, "the incident kill-shot line must reference the dll time");
            StringAssert.Contains("not yet imported", v.note);
            StringAssert.Contains("post-import verdict", v.note);
            StringAssert.DoesNotContain("any edit", v.note);
            Assert.IsEmpty(v.stale_assemblies);
            Assert.IsEmpty(v.never_assemblies);
        }

        [Test]
        public void UpToDate_PostState_OmitsUnimportedCaveat()
        {
            var v = RefreshCompileNote.Compose(null, null, null, editorFocused: true,
                newestDllMtime: "2026-11-02 16:40:00", preState: false);
            Assert.AreEqual(RefreshCompileNote.StateUpToDate, v.state);
            StringAssert.Contains("nothing to compile", v.note);
            StringAssert.DoesNotContain("not yet imported", v.note);
            StringAssert.DoesNotContain("post-import verdict", v.note);
        }

        [Test]
        public void UpToDate_NoDllTime_OmitsReference()
        {
            var v = RefreshCompileNote.Compose(null, null, null, editorFocused: true, newestDllMtime: null);
            Assert.AreEqual(RefreshCompileNote.StateUpToDate, v.state);
            StringAssert.Contains("nothing to compile", v.note);
            StringAssert.DoesNotContain("newest dll", v.note, "no dll time known — must not reference a nonexistent value");
        }

        [Test]
        public void Stale_ListsAssemblies_AndDisclosesMtimeCaveat()
        {
            var v = RefreshCompileNote.Compose(
                new List<string> { "AtomViz.Runtime", "Other.Tests" }, null, null,
                editorFocused: true, newestDllMtime: "2026-10-31 02:21:06");
            Assert.AreEqual(RefreshCompileNote.StateStale, v.state);
            StringAssert.Contains("AtomViz.Runtime", v.note);
            StringAssert.Contains("Other.Tests", v.note);
            StringAssert.Contains("compile requested", v.note);
            StringAssert.Contains("content-identical edit", v.note,
                "mtime caveat must be disclosed — it defuses the 'stale but refresh does nothing' loop");
            StringAssert.DoesNotContain("unfocused", v.note, "focused editor must not carry the background diagnostics");
        }

        [Test]
        public void Stale_Unfocused_AppendsDiagnosticsWithoutFocusGateClaim()
        {
            var v = RefreshCompileNote.Compose(
                new List<string> { "A.Runtime" }, null, null,
                editorFocused: false, newestDllMtime: null);
            StringAssert.Contains("unfocused", v.note);
            StringAssert.Contains("do not assume compilation is waiting for focus", v.note);
            StringAssert.Contains("assembly-reload locks", v.note);
            StringAssert.DoesNotContain("deferred until", v.note);
        }

        [Test]
        public void Never_ListsAssemblies_AndCarriesBackgroundDiagnosticsWhenUnfocused()
        {
            var v = RefreshCompileNote.Compose(
                null, new List<string> { "NewAsm" }, null,
                editorFocused: false, newestDllMtime: null);
            Assert.AreEqual(RefreshCompileNote.StateNever, v.state);
            StringAssert.Contains("NewAsm", v.note);
            StringAssert.Contains("first compile pending", v.note);
            StringAssert.Contains("unfocused", v.note, "never = compile pending — background diagnostics apply");
            StringAssert.Contains("do not assume compilation is waiting for focus", v.note);

            var focusedNote = RefreshCompileNote.Compose(
                null, new List<string> { "NewAsm" }, null,
                editorFocused: true, newestDllMtime: null).note;
            StringAssert.DoesNotContain("unfocused", focusedNote);
        }

        [Test]
        public void Failed_BeatsStale_AsHeadline()
        {
            var v = RefreshCompileNote.Compose(
                new List<string> { "A.Runtime" }, null,
                new List<RefreshCompileNote.FailedCompile> { Failed("A.Runtime", 3, "error CS1503: cannot convert") },
                editorFocused: true, newestDllMtime: null);
            Assert.AreEqual(RefreshCompileNote.StateFailed, v.state, "failed is the headline — stale is its corollary (dll not rewritten)");
            StringAssert.Contains("FAILED", v.note);
            StringAssert.Contains("A.Runtime (3 errors)", v.note);
            StringAssert.Contains("CS1503", v.note);
            StringAssert.Contains("CS1503", v.first_error);
            CollectionAssert.AreEqual(new List<string> { "A.Runtime" }, v.failed_assemblies);
            CollectionAssert.AreEqual(new List<string> { "A.Runtime" }, v.stale_assemblies, "raw facts stay in the lists even when the headline is failed");
        }

        [Test]
        public void Failed_LongError_TruncatedAndSingleLine()
        {
            var longError = new string('x', 120) + "\n" + new string('y', 400);
            var v = RefreshCompileNote.Compose(
                null, null,
                new List<RefreshCompileNote.FailedCompile> { Failed("A.Runtime", 1, longError) },
                editorFocused: true, newestDllMtime: null);
            Assert.That(v.first_error.Length, Is.LessThanOrEqualTo(221), "220 chars + ellipsis");
            Assert.IsFalse(v.first_error.Contains('\n'), "ledger messages must stay single-line in the note");
        }

        [Test]
        public void FailedAndNeverCoexist_BothListsKeepRawFacts()
        {
            var v = RefreshCompileNote.Compose(
                null, new List<string> { "Fresh.Asm" },
                new List<RefreshCompileNote.FailedCompile> { Failed("Broken.Asm", 2, "CS0246") },
                editorFocused: true, newestDllMtime: null);
            Assert.AreEqual(RefreshCompileNote.StateFailed, v.state, "failed outranks never");
            CollectionAssert.AreEqual(new List<string> { "Fresh.Asm" }, v.never_assemblies);
            CollectionAssert.AreEqual(new List<string> { "Broken.Asm" }, v.failed_assemblies);
        }

        [Test]
        public void Failed_HeadlineDoesNotCarryBackgroundDiagnostics()
        {
            var v = RefreshCompileNote.Compose(
                null, null,
                new List<RefreshCompileNote.FailedCompile> { Failed("A.Runtime", 1, "CS1002") },
                editorFocused: false, newestDllMtime: null);
            StringAssert.DoesNotContain("unfocused", v.note, "the compile already ran (and failed) — focus is irrelevant");
        }

        [Test]
        public void Stale_Raced_PostState_NamesFilesAndSaysRefreshAgain()
        {
            var raced = new Dictionary<string, List<string>>
            {
                ["AtomViz.Runtime"] = new() { "Assets/AtomVisualizer/Runtime/BondStage.cs" },
            };
            var v = RefreshCompileNote.Compose(
                new List<string> { "AtomViz.Runtime" }, null, null,
                editorFocused: true, newestDllMtime: null, preState: false, racedFiles: raced);
            Assert.AreEqual(RefreshCompileNote.StateStale, v.state, "a raced edit is not in the dll — the headline is stale");
            CollectionAssert.AreEqual(new List<string> { "AtomViz.Runtime" }, v.raced_assemblies);
            CollectionAssert.AreEqual(new List<string> { "Assets/AtomVisualizer/Runtime/BondStage.cs" }, v.raced_files);
            StringAssert.Contains("RACED", v.note);
            StringAssert.Contains("BondStage.cs", v.note);
            StringAssert.Contains("even though the dll file is newer", v.note,
                "the note must defuse the 'dll is newer, so it must be in' inference that fooled the old verdict");
            StringAssert.Contains("refresh again", v.note);
            StringAssert.DoesNotContain("compile requested as part of this refresh", v.note,
                "post-state must not claim a compile is already on its way");
        }

        [Test]
        public void Stale_NotRaced_LeavesRacedFieldsEmpty()
        {
            var v = RefreshCompileNote.Compose(
                new List<string> { "A.Runtime" }, null, null,
                editorFocused: true, newestDllMtime: null);
            Assert.IsEmpty(v.raced_assemblies);
            Assert.IsEmpty(v.raced_files);
            StringAssert.DoesNotContain("RACED", v.note);
        }

        [Test]
        public void Raced_ManyFiles_FieldCappedAndNoteCountsAll()
        {
            var files = Enumerable.Range(0, 30).Select(i => $"Assets/F{i}.cs").ToList();
            var v = RefreshCompileNote.Compose(
                new List<string> { "A" }, null, null,
                editorFocused: true, newestDllMtime: null,
                racedFiles: new Dictionary<string, List<string>> { ["A"] = files });
            Assert.AreEqual(20, v.raced_files.Count, "machine-readable list is capped");
            StringAssert.Contains("+27 more", v.note, "the note counts every raced file, not just the capped list");
        }

        [Test]
        public void NoOpPointer_SilentOnFirstAndFourth_FiresOnSecondAndThird()
        {
            Assert.IsNull(RefreshCompileNote.NoOpPointer(0));
            Assert.IsNull(RefreshCompileNote.NoOpPointer(1), "first no-op refresh is a legitimate probe");
            StringAssert.Contains("run status", RefreshCompileNote.NoOpPointer(2)!);
            StringAssert.Contains("#2", RefreshCompileNote.NoOpPointer(2)!);
            StringAssert.Contains("run status", RefreshCompileNote.NoOpPointer(3)!);
            Assert.IsNull(RefreshCompileNote.NoOpPointer(4), "an agent that ignored two pointers will not read the fourth — stop repeating");
            Assert.IsNull(RefreshCompileNote.NoOpPointer(17));
        }
    }
}
