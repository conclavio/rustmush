using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

/// <summary>Files, notes, keys and places. Everything is written below one temporary folder.</summary>
[TestFixture]
public sealed class SessionFilesTests
{
    private string _tmp = string.Empty;

    [SetUp]
    public void MakeFolder()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "tacsim_files_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_tmp, recursive: true);

    private static byte[] MakePng(MetaChunk? meta = null)
    {
        using var bmp = new Bitmap(16, 12, PixelFormat.Format32bppArgb);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return meta == null
            ? ms.ToArray()
            : PngMetadataCodec.InjectItxtChunks(ms.ToArray(),
                [new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), Compressed: false)]);
    }

    private static SessionShotEntry AddShot(SessionStore store, string name)
    {
        int seq = store.ReserveNextSequence();
        var entry = new SessionShotEntry { Sequence = seq, FileName = $"{seq:D3}_{name}.png", InferredTitle = name };
        store.SaveShot(entry, MakePng(new MetaChunk { Sequence = seq, FileName = entry.FileName, InferredTitle = name, Location = "DOCK" }));
        return entry;
    }

    private static int[] Numbers(SessionStore store) => store.Manifest.Shots.Select(s => s.Sequence).ToArray();

    // ── Undo and delete ─────────────────────────────────────────────

    [Test]
    public void UndoAndDelete_KeepThePngWithItsNoteAndEntry()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        AddShot(store, "two");
        store.UpdateShotAnnotation(2, null, "keep me");

        var undone = store.UndoLastShot()!;
        Assert.That(undone.FileName, Is.EqualTo("002_two.png"));
        Assert.That(File.Exists(Path.Combine(_tmp, "002_two.png")), Is.False);
        var meta = PngMetadataCodec.ReadTextChunksFromFile(Path.Combine(store.UndoneDirectory, "002_two.png"))[PngChunkKeywords.Meta];
        Assert.That(meta.Text, Does.Contain("keep me"));
        Assert.That(File.ReadAllText(Path.Combine(store.UndoneDirectory, "002_two.json")), Does.Contain("keep me"));

        // The same name again does not replace the first one
        AddShot(store, "two");
        store.DeleteShot(2);
        Assert.That(File.Exists(Path.Combine(store.UndoneDirectory, "002_two.png")), Is.True);
        Assert.That(File.Exists(Path.Combine(store.UndoneDirectory, "002_two-2.png")), Is.True);
        Assert.That(Numbers(new SessionStore(_tmp)), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void AnUndonePngPutBackByHand_IsInTheListAgainWithItsNote()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        AddShot(store, "two");
        store.UpdateShotAnnotation(2, "My title", "my note");
        store.UndoLastShot();
        AddShot(store, "three"); // Takes number 2 again

        File.Move(Path.Combine(store.UndoneDirectory, "002_two.png"), Path.Combine(_tmp, "002_two.png"));
        var again = new SessionStore(_tmp);

        Assert.That(Numbers(again), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(again.Manifest.Shots[1].FileName, Is.EqualTo("002_three.png"));
        Assert.That(again.Manifest.Shots[2].FileName, Is.EqualTo("002_two.png"));
        Assert.That(again.Manifest.Shots[2].DesignNote, Is.EqualTo("my note"));
        Assert.That(again.Manifest.NextSequence, Is.EqualTo(4));
    }

    [Test]
    public void UndoOfAFileThatIsInUse_ChangesNothing()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        string png = Path.Combine(_tmp, "001_one.png");
        using (File.Open(png, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<IOException>(() => store.UndoLastShot());

        Assert.That(File.Exists(png), Is.True);
        Assert.That(Numbers(new SessionStore(_tmp)), Is.EqualTo(new[] { 1 }));
        Assert.That(Directory.EnumerateFiles(store.UndoneDirectory), Is.Empty);
    }

    [Test]
    public void TheFolderUndoneOfTheRoot_IsNoSession()
    {
        var manager = new SessionManager(_tmp);
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        store.UndoLastShot();
        Assert.That(manager.ListSessions().Select(s => s.FolderName), Is.EqualTo(new[] { "." }));
        Assert.That(Path.GetFileName(manager.CreateSession("Undone").OutputDirectory), Is.EqualTo("undone-2"));
    }

    // ── The manifest ────────────────────────────────────────────────

    [Test]
    public void ADamagedManifest_IsKeptAndRebuiltFromThePngFiles()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        AddShot(store, "two");
        store.UpdateShotAnnotation(1, "My title", "my note");
        File.WriteAllText(store.ManifestPath, "{ \"shots\": [ {");

        var again = new SessionStore(_tmp);
        Assert.That(again.Notice, Does.Contain("damaged"));
        Assert.That(Numbers(again), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(again.Manifest.Shots[0].InferredTitle, Is.EqualTo("My title"));
        Assert.That(again.Manifest.Shots[0].DesignNote, Is.EqualTo("my note"));
        Assert.That(again.Manifest.Shots[0].Location, Is.EqualTo("DOCK"));
        string bad = Directory.EnumerateFiles(_tmp, "manifest.json.bad-*").Single();
        Assert.That(File.ReadAllText(bad), Does.StartWith("{ \"shots\""));
    }

    [Test]
    public void AnEntryMadeFromThePng_KeepsTheNumberOfWarnings()
    {
        var meta = new MetaChunk { Sequence = 1, FileName = "001_one.png" };
        meta.Diagnostics.Warnings.Add("a field is missing");
        File.WriteAllBytes(Path.Combine(_tmp, "001_one.png"), MakePng(meta));
        Assert.That(new SessionStore(_tmp).Manifest.Shots.Single().WarningCount, Is.EqualTo(1));
    }

    [Test]
    public void AManifestThatCannotBeRead_IsAnErrorAndNotAnEmptySession()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        string before = File.ReadAllText(store.ManifestPath);
        using (File.Open(store.ManifestPath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => _ = new SessionStore(_tmp));
        Assert.That(File.ReadAllText(store.ManifestPath), Is.EqualTo(before));
    }

    [Test]
    public void ADamagedPng_DoesNotStopTheSession()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "001_cut-off.png"), MakePng()[..40]);
        var store = new SessionStore(_tmp);
        Assert.That(store.Manifest.Shots, Is.Empty);
        Assert.That(store.Notice, Does.Contain("damaged"));
        Assert.That(store.ReserveNextSequence(), Is.EqualTo(2));
    }

    [Test]
    public void TwoStoresOnOneSession_LoseNothingOfEachOther()
    {
        var studio = new SessionStore(_tmp);
        AddShot(studio, "one");
        var once = new SessionStore(_tmp);
        AddShot(once, "two");
        studio.UpdateShotAnnotation(1, null, "a note");
        AddShot(once, "three");
        AddShot(studio, "four");

        var fresh = new SessionStore(_tmp);
        Assert.That(Numbers(fresh), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(fresh.Manifest.Shots[0].DesignNote, Is.EqualTo("a note"));
        Assert.That(studio.ReserveNextSequence(), Is.Not.EqualTo(once.ReserveNextSequence()));
    }

    [Test]
    public void AShotWhoseListCannotBeWritten_IsStillTaken()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        using (File.Open(store.ManifestPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            AddShot(store, "two");
        Assert.That(store.LastWarning, Does.Contain("manifest.json"));
        Assert.That(Numbers(store), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(Numbers(new SessionStore(_tmp)), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(Directory.EnumerateFiles(_tmp, "*.tmp"), Is.Empty);
    }

    [Test]
    public void AGalleryThatCannotBeWritten_IsOnlyAWarning()
    {
        var store = new SessionStore(_tmp);
        AddShot(store, "one");
        using (File.Open(store.IndexHtmlPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            AddShot(store, "two");
        Assert.That(store.LastWarning, Does.Contain("index.html"));
        Assert.That(Numbers(new SessionStore(_tmp)), Is.EqualTo(new[] { 1, 2 }));
        AddShot(store, "three");
        Assert.That(store.LastWarning, Is.Null);
    }

    [Test]
    public void AFailedWrite_LeavesTheOldFileAndNoTmp()
    {
        string path = Path.Combine(_tmp, "a.txt");
        File.WriteAllText(path, "old");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.That(() => AtomicFile.Write(path, "new"), Throws.InstanceOf<SystemException>());
        Assert.That(File.ReadAllText(path), Is.EqualTo("old"));
        Assert.That(Directory.GetFiles(_tmp), Has.Length.EqualTo(1));
    }

    [Test]
    public void FindSession_KnowsFolderAndDisplayNameAndCreatesNothing()
    {
        var manager = new SessionManager(_tmp);
        string dir = manager.CreateSession("Tutorial Review").OutputDirectory;
        Assert.That(manager.FindSession("Tutorial Review"), Is.EqualTo(dir));
        Assert.That(manager.FindSession("tutorial-review"), Is.EqualTo(dir));
        Assert.That(manager.FindSession("No Such <Session>"), Is.Null);
        Assert.That(Directory.GetDirectories(_tmp), Has.Length.EqualTo(1));
    }

    // ── Notes ───────────────────────────────────────────────────────

    [Test]
    public void AnAnnotation_KeepsFieldsItDoesNotKnow_AndTellsWhenThePngHasNone()
    {
        var store = new SessionStore(_tmp);
        var entry = AddShot(store, "one");
        string png = Path.Combine(_tmp, entry.FileName);
        File.WriteAllBytes(png, PngMetadataCodec.InjectItxtChunks(File.ReadAllBytes(png),
            [new PngTextChunk(PngChunkKeywords.Meta, """{"inferredTitle":"one","fieldOfANewerVersion":7}""", Compressed: false)]));

        Assert.That(store.UpdateShotAnnotation(1, "Two — «2»", "a note", out bool inPng), Is.True);
        Assert.That(inPng, Is.True);
        string meta = PngMetadataCodec.ReadTextChunksFromFile(png)[PngChunkKeywords.Meta].Text;
        Assert.That(meta, Does.Contain("fieldOfANewerVersion").And.Contain("Two — «2»").And.Contain("a note"));

        File.WriteAllBytes(png, MakePng());
        Assert.That(store.UpdateShotAnnotation(1, null, "list only", out inPng), Is.True);
        Assert.That(inPng, Is.False);
        Assert.That(new SessionStore(_tmp).Manifest.Shots[0].DesignNote, Is.EqualTo("list only"));
        Assert.That(store.UpdateShotAnnotation(9, null, "nobody", out _), Is.False);
    }

    [Test]
    public void AnAnnotationThatCannotBeWritten_ChangesNoEntry()
    {
        var store = new SessionStore(_tmp);
        var entry = AddShot(store, "one");
        using (File.Open(Path.Combine(_tmp, entry.FileName), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.That(() => store.UpdateShotAnnotation(1, "new", "note"), Throws.InstanceOf<SystemException>());
        Assert.That(store.Manifest.Shots[0].InferredTitle, Is.EqualTo("one"));
        Assert.That(store.Manifest.Shots[0].DesignNote, Is.Null);
    }

    private static IEnumerable<Control> AllControls(Control c) =>
        c.Controls.Cast<Control>().SelectMany(x => AllControls(x).Prepend(x));

    [Test, Apartment(ApartmentState.STA)]
    public void Inspector_KeepsTypedTextWhenShotsAreLoaded()
    {
        using var inspector = new MetadataInspectorControl();
        TextBox note = AllControls(inspector).OfType<TextBox>().Single(t => t.Multiline);
        var saves = new List<(int Sequence, string? Note)>();
        bool works = true;
        inspector.AnnotationSaver = (_, seq, _, text) => { if (works) saves.Add((seq, text)); return works; };
        var one = new SessionShotEntry { Sequence = 1, InferredTitle = "one" };
        var two = new SessionShotEntry { Sequence = 2, InferredTitle = "two", DesignNote = "old" };
        string png1 = Path.Combine(_tmp, "1.png"), png2 = Path.Combine(_tmp, "2.png");

        // The same shot again, as after a capture with "Follow latest" off
        inspector.LoadScreenshot(png1, one);
        note.Text = "typed";
        inspector.LoadScreenshot(png1, one);
        Assert.That(note.Text, Is.EqualTo("typed"));
        Assert.That(saves, Is.Empty);

        // Another shot: saved for the old one first
        inspector.LoadScreenshot(png2, two);
        Assert.That(saves, Is.EqualTo(new[] { (1, (string?)"typed") }));
        Assert.That(note.Text, Is.EqualTo("old"));

        // Nothing typed, nothing saved
        inspector.LoadScreenshot(png1, one);
        Assert.That(saves, Has.Count.EqualTo(1));

        // A save that fails keeps the text for the shot
        works = false;
        note.Text = "second";
        inspector.LoadScreenshot(png2, two);
        Assert.That(inspector.HasNotSaved, Is.True);
        inspector.LoadScreenshot(png1, one);
        Assert.That(note.Text, Is.EqualTo("second"));
        works = true;
        inspector.ClearSelection();
        Assert.That(saves[^1], Is.EqualTo((1, (string?)"second")));
        Assert.That(inspector.HasNotSaved, Is.False);
    }

    [Test, Apartment(ApartmentState.STA)]
    public void ANoteThatCouldNotBeSaved_NeverGoesToAShotOfAnotherSession()
    {
        var oldSession = new SessionStore(Path.Combine(_tmp, "old"));
        var newSession = new SessionStore(Path.Combine(_tmp, "new"));
        var oldShot = AddShot(oldSession, "same"); // The number and the file name are the same in both
        AddShot(newSession, "same");
        newSession.UpdateShotAnnotation(1, "Mine", "note of the new session");
        string oldPng = Path.Combine(oldSession.OutputDirectory, oldShot.FileName);
        string newPng = Path.Combine(newSession.OutputDirectory, oldShot.FileName);
        byte[] before = File.ReadAllBytes(newPng);

        using var inspector = new MetadataInspectorControl();
        TextBox note = AllControls(inspector).OfType<TextBox>().Single(t => t.Multiline);
        var store = oldSession;
        bool works = false;
        inspector.AnnotationSaver = (png, _, title, text) => works && store.UpdateShotAnnotation(png, title, text, out bool _);
        inspector.LoadScreenshot(oldPng, oldShot);
        note.Text = "note of the old session";

        // As the studio does when it goes to another session, with a save that fails only at first
        Assert.That(inspector.SaveUnsavedText(), Is.False);
        works = true;
        store = newSession;
        inspector.ClearSelection();
        Assert.That(File.ReadAllBytes(newPng), Is.EqualTo(before));
        Assert.That(new SessionStore(newSession.OutputDirectory).Manifest.Shots[0].DesignNote, Is.EqualTo("note of the new session"));
        Assert.That(inspector.HasNotSaved, Is.True);

        // Back in the old session the text is there again and is saved
        store = oldSession;
        inspector.LoadScreenshot(oldPng, oldShot);
        Assert.That(note.Text, Is.EqualTo("note of the old session"));
        inspector.ClearSelection();
        Assert.That(oldSession.Manifest.Shots[0].DesignNote, Is.EqualTo("note of the old session"));
        Assert.That(inspector.HasNotSaved, Is.False);
    }

    [Test, Apartment(ApartmentState.STA)]
    public void Inspector_SaysSavedOnlyWhenItIs()
    {
        using var inspector = new MetadataInspectorControl();
        var button = AllControls(inspector).OfType<Button>().Single(b => b.Text.StartsWith("Save Title"));
        bool works = false;
        inspector.AnnotationSaver = (_, _, _, _) => works;
        inspector.LoadScreenshot(Path.Combine(_tmp, "1.png"), new SessionShotEntry { Sequence = 1, InferredTitle = "one" });

        void Click() => typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(button, [EventArgs.Empty]);
        bool Shows(string text) => AllControls(inspector).OfType<Label>().Any(l => l.Text == text);

        Click();
        Assert.That(Shows("Not saved"), Is.True);
        Assert.That(Shows("Saved!"), Is.False);
        works = true;
        Click();
        Assert.That(Shows("Saved!"), Is.True);
    }

    [Test, Apartment(ApartmentState.STA)]
    public void IsTyping_SeesATextBoxInsideNestedContainers()
    {
        using var form = new Form();
        var split = new SplitContainer();
        var inner = new UserControl();
        var box = new TextBox();
        var list = new ListBox();
        inner.Controls.AddRange([box, list]);
        split.Panel2.Controls.Add(inner);
        form.Controls.Add(split);

        inner.ActiveControl = box;
        split.ActiveControl = inner;
        form.ActiveControl = split;
        Assert.That(MainStudioForm.IsTyping(form), Is.True);
        inner.ActiveControl = list;
        Assert.That(MainStudioForm.IsTyping(form), Is.False);
    }

    // ── Keys ────────────────────────────────────────────────────────

    [Test]
    public void HotkeyGate_HoldsTheKeysOnlyWhileTheGameIsInFront()
    {
        HotkeyParser.TryParse("F4", out var f4, out _);
        var held = new HashSet<int>();
        bool inFront = false, free = true;
        var gate = new HotkeyGate((id, _) => free && held.Add(id), id => held.Remove(id), () => inFront);

        Assert.That(gate.Set(1, f4!), Is.True);
        Assert.That(held, Is.Empty);
        inFront = true;
        gate.Update();
        gate.Update();
        Assert.That(held, Is.EqualTo(new[] { 1 }));
        inFront = false;
        gate.Update();
        Assert.That(held, Is.Empty);

        // Another program has the key: said once, and tried again later
        free = false;
        Assert.That(gate.Set(1, f4!), Is.False);
        free = inFront = true;
        gate.Update();
        Assert.That(held, Is.EqualTo(new[] { 1 }));

        // While the options dialog records a key, nothing comes back
        gate.Clear();
        gate.Update();
        Assert.That(held, Is.Empty);
    }

    [Test]
    public void CapturePresses_KeepOnePressAndTellOfTheNext()
    {
        var presses = new CapturePresses();
        Assert.That(presses.Press(), Is.EqualTo(PressResult.Start));
        Assert.That(presses.Press(), Is.EqualTo(PressResult.Waits));
        Assert.That(presses.Press(), Is.EqualTo(PressResult.Dropped));
        Assert.That(presses.Done(), Is.True);
        Assert.That(presses.Press(), Is.EqualTo(PressResult.Start));
        Assert.That(presses.Done(), Is.False);
        Assert.That(presses.Busy, Is.False);
    }

    // ── The window ──────────────────────────────────────────────────

    [Test]
    public void IsGame_NeverTakesTheToolForTheGame()
    {
        static bool IsGame(string process, string title, int pid = -1, string windowClass = "UnityWndClass") =>
            WindowCapture.IsGame(pid, process, title, windowClass, "RustMUSH_TacSim", "TacSim 3D");

        Assert.That(IsGame("RustMUSH_TacSim", ""), Is.True);
        Assert.That(IsGame("renamed-build", "TacSim 3D"), Is.True);
        Assert.That(IsGame("tacsim-shot", "TacSim Shot Studio"), Is.False);
        Assert.That(IsGame("tacsim-shot", "TacSim 3D"), Is.False);
        Assert.That(IsGame("RustMUSH_TacSim", "TacSim 3D", Environment.ProcessId), Is.False);
        Assert.That(IsGame("TacSimShot.Tests", "x"), Is.False);
        Assert.That(WindowCapture.IsGame(-1, "RustMUSH_TacSim", "", "", "RustMUSH_TacSim.exe", ""), Is.True);

        // The title alone is not enough
        Assert.That(IsGame("chrome", "Add TacSim 3D screenshot tool - Pull Request", windowClass: "Chrome_WidgetWin_1"), Is.False);
        Assert.That(IsGame("notepad", "TacSim 3D.txt", windowClass: "Notepad"), Is.False);
        Assert.That(IsGame("RustMUSH_TacSim", "TacSim 3D", windowClass: "SomeOtherClass"), Is.True);
    }

    [Test]
    public void ChooseFallback_CopiesTheScreenOnlyWithTheGameInFront()
    {
        using var black = new Bitmap(4, 4);
        using var screen = new Bitmap(4, 4);

        var behind = WindowCapture.ChooseFallback(black, gameInFront: false, () => throw new AssertionException("copied the screen"));
        Assert.That(behind.Picture, Is.SameAs(black));
        Assert.That(behind.Method, Is.EqualTo("PrintWindow"));
        Assert.That(behind.Warning, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(() => WindowCapture.ChooseFallback(null, gameInFront: false, () => screen));

        // BitBlt failed
        Assert.That(WindowCapture.ChooseFallback(black, gameInFront: true, () => null).Picture, Is.SameAs(black));
        Assert.Throws<InvalidOperationException>(() => WindowCapture.ChooseFallback(null, gameInFront: true, () => null));

        var front = WindowCapture.ChooseFallback(black, gameInFront: true, () => screen);
        Assert.That(front.Picture, Is.SameAs(screen));
        Assert.That(front.Method, Is.EqualTo("ScreenBitBlt"));
        Assert.That(front.Warning, Is.Not.Null);
    }

    // ── Settings ────────────────────────────────────────────────────

    [Test]
    public void SwitchesOfTheCommandLine_AreNotSaved()
    {
        var saved = new AppSettings();
        var run = new SettingsOverrides { EnableMemory = false, ProcessName = "other" }.ApplyTo(saved);
        Assert.That(run.EnableMemory, Is.False);
        Assert.That(run.ProcessName, Is.EqualTo("other"));
        Assert.That(saved.EnableMemory, Is.True);

        // The dialog shows the values of the run; only a change in it is saved
        var result = run.Clone();
        result.PlaySound = false;
        var next = AppSettings.WithDialogChanges(saved, run, result);
        Assert.That(next.EnableMemory, Is.True);
        Assert.That(next.ProcessName, Is.EqualTo(saved.ProcessName));
        Assert.That(next.PlaySound, Is.False);
    }

    [Test]
    public void RootInstance_AllowsOneForEachRootAndCallsTheFirst()
    {
        using var called = new ManualResetEventSlim();
        using (var first = RootInstance.TryTake(_tmp))
        {
            Assert.That(first, Is.Not.Null);
            first!.OnSecondStart(called.Set);
            Assert.That(RootInstance.TryTake(_tmp.ToUpperInvariant() + Path.DirectorySeparatorChar), Is.Null);
            Assert.That(called.Wait(TimeSpan.FromSeconds(10)), Is.True);
            using var other = RootInstance.TryTake(Path.Combine(_tmp, "other"));
            Assert.That(other, Is.Not.Null);
        }
        using var after = RootInstance.TryTake(_tmp);
        Assert.That(after, Is.Not.Null);
    }

    // ── The root folder ─────────────────────────────────────────────

    private RootPlaces Places() => new(
        Path.Combine(_tmp, "checkout", "tacsim_shots"),
        Path.Combine(_tmp, "Pictures", "tacsim_shots"),
        Path.Combine(_tmp, "local", "settings.json"));

    /// <summary>All files with their content, to see that nothing changed.</summary>
    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(dir, f), f => Convert.ToHexString(File.ReadAllBytes(f)));

    private static void MakeOldSessions(RootPlaces places)
    {
        var manager = new SessionManager(places.CheckoutShots);
        var session = manager.CreateSession("Design Session");
        AddShot(session, "one");
        AddShot(session, "two");
        session.UpdateShotAnnotation(2, null, "a note");
        AddShot(manager.CreateSession("Later Session"), "other");
        AddShot(new SessionStore(places.CheckoutShots), "straight-in-the-root");
        new AppSettings { LastSessionFolder = "design-session", UndoHotkey = "none" }.Save(places.CheckoutShots);
    }

    [Test]
    public void FirstStart_CopiesTheSessionsAndGoesOnInTheSameOne()
    {
        var places = Places();
        MakeOldSessions(places);
        var before = Snapshot(places.CheckoutShots);

        var choice = ShotsRoot.Resolve(null, places);
        Assert.That(choice.Directory, Is.EqualTo(places.DefaultRoot));
        Assert.That(choice.Failed, Is.False);
        Assert.That(choice.Notice, Does.Contain("4 picture"));
        Assert.That(Snapshot(places.CheckoutShots), Is.EqualTo(before));
        Assert.That(Snapshot(places.DefaultRoot), Is.EqualTo(before));

        var settings = AppSettings.Load(choice.Directory);
        Assert.That(settings.UndoHotkey, Is.EqualTo("none"));
        var session = new SessionManager(choice.Directory).OpenInitialSession(settings.LastSessionFolder);
        Assert.That(session.Manifest.SessionName, Is.EqualTo("Design Session"));
        Assert.That(session.Manifest.Shots[1].DesignNote, Is.EqualTo("a note"));
        Assert.That(session.Manifest.NextSequence, Is.EqualTo(3));

        // The second start copies nothing, also when the old folder has more by now
        AddShot(new SessionManager(places.CheckoutShots).OpenSession("design-session"), "late");
        var again = ShotsRoot.Resolve(null, places);
        Assert.That(again, Is.EqualTo(new RootChoice(places.DefaultRoot)));
        Assert.That(new SessionStore(session.OutputDirectory).Manifest.Shots, Has.Count.EqualTo(2));
    }

    [Test]
    public void FirstStart_OverwritesNoSessionOfTheNewRoot()
    {
        var places = Places();
        MakeOldSessions(places);
        var there = new SessionManager(places.DefaultRoot).CreateSession("Design Session");
        AddShot(there, "mine");
        AddShot(new SessionStore(places.DefaultRoot), "mine-in-the-root");
        var before = Snapshot(places.DefaultRoot);

        var choice = ShotsRoot.Resolve(null, places);
        var after = Snapshot(places.DefaultRoot);
        foreach (var (file, content) in before)
            Assert.That(after[file], Is.EqualTo(content), file);
        Assert.That(choice.Notice, Does.Contain("design-session-2").And.Contain("root-session"));
        Assert.That(AppSettings.Load(choice.Directory).LastSessionFolder, Is.EqualTo("design-session-2"));
        Assert.That(new SessionStore(Path.Combine(places.DefaultRoot, "design-session-2")).Manifest.Shots, Has.Count.EqualTo(2));
        Assert.That(File.Exists(Path.Combine(places.DefaultRoot, "root-session", "001_straight-in-the-root.png")), Is.True);
    }

    [Test]
    public void ACopyThatFailsHalfWay_DoesNotCountAndIsDoneAtTheNextStart()
    {
        var places = Places();
        MakeOldSessions(places);
        var before = Snapshot(places.CheckoutShots);
        string locked = Path.Combine(places.CheckoutShots, "later-session", "001_other.png");
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var failed = ShotsRoot.Resolve(null, places);
            Assert.That(failed.Failed, Is.True);
            Assert.That(failed.Directory, Is.EqualTo(places.CheckoutShots));
            Assert.That(failed.Notice, Does.Contain("could not be copied"));
        }
        Assert.That(File.Exists(places.SettingsPath), Is.False);
        Assert.That(Directory.EnumerateFileSystemEntries(places.DefaultRoot), Is.Empty);

        var choice = ShotsRoot.Resolve(null, places);
        Assert.That(choice.Failed, Is.False);
        Assert.That(Snapshot(choice.Directory), Is.EqualTo(before));
    }

    [Test]
    public void AFileThatDidNotArriveWhole_StopsTheCopy()
    {
        var places = Places();
        MakeOldSessions(places);
        var failed = ShotsRoot.Resolve(null, places, copyFile: (from, to) =>
        {
            byte[] bytes = File.ReadAllBytes(from);
            if (from.EndsWith("002_two.png")) bytes[^1] ^= 1; // The same length, another content
            File.WriteAllBytes(to, bytes);
        });
        Assert.That(failed.Failed, Is.True);
        Assert.That(failed.Directory, Is.EqualTo(places.CheckoutShots));
        Assert.That(File.Exists(places.SettingsPath), Is.False);
        Assert.That(Directory.EnumerateFileSystemEntries(places.DefaultRoot), Is.Empty);
    }

    [Test]
    public void ACopyThatWasNotRemembered_IsNotMadeTwice()
    {
        var places = Places();
        MakeOldSessions(places);
        ShotsRoot.Resolve(null, places);
        File.Delete(places.SettingsPath);
        var before = Snapshot(places.DefaultRoot);

        Assert.That(ShotsRoot.Resolve(null, places).Failed, Is.False);
        Assert.That(Snapshot(places.DefaultRoot), Is.EqualTo(before));
    }

    [Test]
    public void Out_WinsAndIsNotRemembered_AndTheChosenRootIs()
    {
        var places = Places();
        MakeOldSessions(places);
        string other = Path.Combine(_tmp, "other");
        Assert.That(ShotsRoot.Resolve(other, places), Is.EqualTo(new RootChoice(other)));
        Assert.That(Directory.Exists(places.DefaultRoot), Is.False);
        Assert.That(File.Exists(places.SettingsPath), Is.False);

        ShotsRoot.Remember(places.SettingsPath, other);
        var log = new List<string>();
        Assert.That(ShotsRoot.Resolve(null, places, log.Add), Is.EqualTo(new RootChoice(other)));
        Assert.That(log.Single(), Does.Contain(places.CheckoutShots));
        Assert.That(ShotsRoot.Resolve(places.CheckoutShots, places).Directory, Is.EqualTo(places.CheckoutShots));
    }

    [Test]
    public void ACheckoutWithoutSessions_GetsTheDefaultRoot()
    {
        var places = Places();
        Assert.That(ShotsRoot.Resolve(null, places), Is.EqualTo(new RootChoice(places.DefaultRoot)));
        Assert.That(Directory.Exists(places.CheckoutShots), Is.False);
    }
}
