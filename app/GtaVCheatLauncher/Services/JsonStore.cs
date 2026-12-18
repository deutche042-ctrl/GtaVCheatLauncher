using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Small JSON helper built on the .NET Framework serializer: no third-party package,
    /// no extra DLL next to the exe. Used for settings.json and cheats.json.
    /// </summary>
    internal static class JsonStore
    {
        public static T? Deserialize<T>(string json) where T : class
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(stream) as T;
            }
        }

        public static string Serialize<T>(T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(
                           stream, new UTF8Encoding(false), ownsStream: false, indent: true, indentChars: "  "))
                {
                    serializer.WriteObject(writer, value);
                    writer.Flush();
                }

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}
