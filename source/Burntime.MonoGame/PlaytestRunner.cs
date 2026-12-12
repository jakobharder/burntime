#if DEBUG
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Burntime.Framework;
using Burntime.Remaster;
using FileSystem = Burntime.Platform.IO.FileSystem;

namespace Burntime.MonoGame;

// One line in, one settled JSON observation out. Only read stdin off the game thread.
sealed class PlaytestRunner(string output, string? fixture) : IVisualTestRunner
{
    public string OutputDirectory => output;
    const float Step = 1f / 60;
    readonly Stopwatch timeout = Stopwatch.StartNew();
    readonly JsonSerializerOptions json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    static readonly string[] Fixtures = ["map", "manual", "location", "inventory", "room", "trader",
        "doctor", "pub", "restaurant", "info", "statistics", "church", "options", "construction-undiscovered"];
    Task<string?>? read;
    InputAction held;
    Playtest? session;
    string? error, screenshot;
    int steps, ready;
    long frame;

    internal static int Run(string[] args)
    {
        if (args.Length is < 3 or > 4 || !int.TryParse(args[2], out var seed) ||
            (args.Length == 4 && !Fixtures.Contains(args[3])))
        {
            Console.Error.WriteLine("Usage: --playtest NEW_DIRECTORY SEED [FIXTURE]\n" + string.Join(" ", Fixtures));
            return 2;
        }
        var dir = Path.GetFullPath(args[1]);
        if (Directory.Exists(dir)) return 2;
        FileSystem.UserFolderOverride = Path.Combine(dir, "user");
        Directory.CreateDirectory(FileSystem.UserFolderOverride);
        File.WriteAllText(Path.Combine(FileSystem.UserFolderOverride, "user.txt"),
            "newgfx=true\nprompts=2\nlanguage=en\nfullscreen=false\nmusic=off\nmap_music=none\ncontroller_glyphs=xbox\n");
        Platform.Math.SetRandomSeed(seed);
        using var game = new BurntimeGame { VisualTest = new PlaytestRunner(dir, args.ElementAtOrDefault(3)) };
        game.Run();
        return 0;
    }

    public void Update(BurntimeGame game, BurntimeClassic app)
    {
        if (session == null)
        {
            app.LastInputMode = InputMode.Keyboard;
            app.Process(0);
            if (fixture != null)
            {
                var scenes = new VisualTestScenes(app);
                if (fixture == "trader") scenes.Open("location");
                scenes.Open(fixture);
                app.RenderMouse = true;
            }
            session = new(app);
        }

        if (read is { IsCompleted: true })
        {
            string command = read.Result?.Trim() ?? "quit";
            read = null;
            timeout.Restart();
            ready = 0;
            error = screenshot = null;
            Platform.Log.Info($"PLAYTEST {frame} {app.SceneManager.PlaytestScene.GetType().Name}: {command}");
            string[] args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (args)
            {
                case ["quit"]: game.Exit(); return;
                case ["observe"]: break;
                case ["read"]: game.MainTarget.PlaytestText = new(); break;
                case ["screenshot"]: screenshot = Path.Combine(output, $"frame-{frame}.png"); break;
                case ["hold", var name, var duration] when Enum.TryParse<InputAction>(name, true, out var action) &&
                    Enum.IsDefined(action) && int.TryParse(duration, out int count) && count is > 0 and <= 36000:
                    app.LastInputMode = InputMode.Keyboard;
                    held = action;
                    app.InputManager.SetDown(InputSource.Keyboard, held, true);
                    app.InputManager.Press(held);
                    steps = count;
                    break;
                case ["step", var value] when int.TryParse(value, out int n) && n is > 0 and <= 36000:
                    steps = n;
                    break;
                default:
                    error = session.Execute(args, frame);
                    if (error == null) steps = 1;
                    break;
            }
        }

        int batch = System.Math.Min(steps, 32);
        for (int i = 0; i < batch; i++) app.Process(Step);
        steps -= batch;
        frame += batch;
        if (steps == 0 && held != InputAction.None)
        {
            app.InputManager.ClearDown(InputSource.Keyboard);
            held = InputAction.None;
        }
        if (batch == 0 && read == null) app.Process(0);
        game.MainTarget.Elapsed = Step * batch;
        game.MainTarget.TotalElapsed += game.MainTarget.Elapsed;
        game.MainTarget.PlaytestText?.Clear();
        game.RenderDevice.Begin();
        app.Render(game.MainTarget);
        game.RenderDevice.End();
    }

    public void Capture(BurntimeGame game)
    {
        if (read != null || session == null) return;
        if (timeout.Elapsed.TotalSeconds > 30)
        {
            error = "Timed out waiting for scene";
            steps = 0;
        }
        else
        {
            if (steps > 0 || (fixture == null && session.WaitingForTurn) || game.IsLoading || game.ResourceManager.IsLoading || game.LoadingStack != 0 ||
                game.BlendOverlay.BlendState != 0)
            {
                ready = 0;
                return;
            }
            if (++ready < 2) return;
        }
        if (screenshot != null) VisualTestRunner.SaveScreenshot(game, screenshot);
        Console.WriteLine(JsonSerializer.Serialize(session.Observe(frame, error, screenshot), json));
        game.MainTarget.PlaytestText = null;
        read = Task.Run(Console.ReadLine);
    }
}
#endif
