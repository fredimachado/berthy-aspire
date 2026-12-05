using System.Globalization;
using System.Text.Json;

// Records how it was called to <manifest-dir>/fake-berthy.json, prints one marker line to stdout and one to stderr,
// then exits with the code in <manifest-dir>/fake-berthy-exit, or 0 when that file is absent. DeployStepTests reads
// both files. BerthyProcessTests select a misbehaviour with <manifest-dir>/fake-berthy-mode:
//   flood       write 2 MiB to stdout, more than a pipe holds, before exiting
var index = Array.IndexOf(args, "--manifest-dir");
if (index < 0 || index + 1 >= args.Length)
{
    Console.Error.WriteLine("fake berthy: --manifest-dir is missing.");
    return 64;
}

var directory = args[index + 1];
var call = new
{
    Args = args,
    ManifestExisted = File.Exists(Path.Combine(directory, "berthy.yml")),
    BerthyConfig = Environment.GetEnvironmentVariable("BERTHY_CONFIG"),
    TokenStore = Environment.GetEnvironmentVariable("BERTHY_TOKEN_STORE"),
    BerthyEnvSet = Environment.GetEnvironmentVariable("BERTHY_ENV") is not null,
};
File.WriteAllText(Path.Combine(directory, "fake-berthy.json"), JsonSerializer.Serialize(call, JsonSerializerOptions.Web));
Console.WriteLine("fake berthy: deploy recorded");
Console.Error.WriteLine("fake berthy: stderr marker");

var modeFile = Path.Combine(directory, "fake-berthy-mode");
switch (File.Exists(modeFile) ? File.ReadAllText(modeFile).Trim() : "")
{
    case "flood":
        var line = new string('x', 1023);
        for (var i = 0; i < 2048; i++)
        {
            Console.WriteLine(line);
        }

        break;
}

var exitFile = Path.Combine(directory, "fake-berthy-exit");
return File.Exists(exitFile) ? int.Parse(File.ReadAllText(exitFile).Trim(), CultureInfo.InvariantCulture) : 0;
