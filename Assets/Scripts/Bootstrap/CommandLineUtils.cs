using System;

namespace TanksKombat2.Bootstrap
{
    public static class CommandLineUtils
    {
        public static bool TryGetCommandLineValueFromKey(string key, out string value)
        {
            return TryGetCommandLineValueFromKey(Environment.GetCommandLineArgs (), key, out value);
        }

        public static bool TryGetCommandLineValueFromKey<T>(string key, out T value) where T : struct
        {
            value = default;
            return TryGetCommandLineValueFromKey(key, out string arg) && Enum.TryParse(arg, true, out value);
        }
        
        public static bool TryGetCommandLineValueFromKey(string key, out int value)
        {
            return TryGetCommandLineValueFromKey(Environment.GetCommandLineArgs (), key, out value);
        }

        // Searches args for "-<key>" (case-insensitive) and returns the argument that follows it as the value.
        // A key that is the last argument has no value, so it is not a match.
        public static bool TryGetCommandLineValueFromKey(string[] args, string key, out string value)
        {
            for (int i = 0; i < args.Length; i++) {
                if (args[i].Equals($"-{key}", StringComparison.OrdinalIgnoreCase)) {
                    bool hasValue = i + 1 < args.Length;
                    value = hasValue ? args[i + 1] : string.Empty;
                    return  hasValue;
                }
            }

            value = string.Empty;
            return false;
        }

        public static bool TryGetCommandLineValueFromKey<T>(string[] args, string key, out T value) where T : struct
        {
            value = default;
            return TryGetCommandLineValueFromKey(args, key, out string arg) && Enum.TryParse(arg, true, out value);
        }

        public static bool TryGetCommandLineValueFromKey(string[] args, string key, out int value)
        {
            value = -1;
            return TryGetCommandLineValueFromKey(args, key, out string arg) && int.TryParse(arg, out value);
        }
    }
}
