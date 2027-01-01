using System.Text;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// What the installer or the web view set up: the data folder and the port. Both stand in
/// setup.yaml in the setup folder, which holds the server's log as well. The setup folder lies
/// where each system keeps a program's settings for this machine alone: on Windows in the local
/// application data, which a roaming profile does not carry to another machine, since the data
/// folder's path belongs to this machine; on macOS in Application Support; on Linux in the
/// configuration folder of the XDG base directories.
/// </summary>
internal sealed record Setup(string? DataFolder, int Port)
{
    public const int DefaultPort = 48800;
    public const string FileName = "setup.yaml";

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(
            OperatingSystem.IsWindows() ? Environment.SpecialFolder.LocalApplicationData : Environment.SpecialFolder.ApplicationData,
            // Without it, .NET answers an empty path where the folder does not exist yet, such as
            // ~/.config on a new Linux account, and the setup folder would turn relative.
            Environment.SpecialFolderOption.DoNotVerify),
        "McDarg");

    /// <summary>
    /// Reads setup.yaml from <paramref name="folder"/>. A missing file is an installation that
    /// asked nothing: no data folder yet and the default port.
    /// </summary>
    public static Setup Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            return new Setup(null, DefaultPort);

        IList<YamlDocument> documents;
        try
        {
            documents = YamlText.Read(File.ReadAllText(path, new UTF8Encoding(false, throwOnInvalidBytes: true)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SetupException($"{path} cannot be read: {e.Message}");
        }
        catch (DecoderFallbackException)
        {
            throw new SetupException($"{path} is not valid UTF-8.");
        }
        catch (FaultException e)
        {
            throw new SetupException($"{path} cannot be used: {e.Message}");
        }

        if (documents.Count == 0)
            return new Setup(null, DefaultPort);
        if (documents[0].RootNode is not YamlMappingNode fields)
            throw new SetupException($"{path} holds no fields.");

        string? dataFolder = null;
        int port = DefaultPort;
        foreach (var (keyNode, valueNode) in fields.Children)
        {
            string key = (keyNode as YamlScalarNode)?.Value ?? "";
            string? value = (valueNode as YamlScalarNode)?.Value;
            switch (key)
            {
                case "data-folder":
                    dataFolder = string.IsNullOrWhiteSpace(value)
                        ? throw new SetupException($"{path} names no folder in data-folder.")
                        : Path.IsPathFullyQualified(value)
                            ? value
                            : throw new SetupException($"{path} has the data folder {value}, where a full path belongs.");
                    break;
                case "port":
                    port = int.TryParse(value, out int number) && number is >= 1 and <= 65535
                        ? number
                        : throw new SetupException($"{path} has the port {value}, where a number from 1 to 65535 belongs.");
                    break;
                default:
                    throw new SetupException($"{path} has the field {key}, which McDarg does not know.");
            }
        }
        return new Setup(dataFolder, port);
    }

    /// <summary>The text of setup.yaml that names <paramref name="dataFolder"/> and <paramref name="port"/>, which <see cref="Read"/> reads back.</summary>
    public static string Text(string dataFolder, int port) =>
        $"data-folder: '{dataFolder.Replace("'", "''")}'\nport: {port}\n";

    /// <summary>Writes setup.yaml into <paramref name="setupFolder"/>, which it creates where it is missing.</summary>
    public static void Write(string setupFolder, string dataFolder, int port)
    {
        Directory.CreateDirectory(setupFolder);
        SafeFile.Write(Path.Combine(setupFolder, FileName), Encoding.UTF8.GetBytes(Text(dataFolder, port)));
    }
}

/// <summary>A setup file that cannot be read; its message names the file and the fault.</summary>
internal sealed class SetupException(string message) : Exception(message);
