using System;
using System.Collections.Generic;
using System.Text;

namespace LlamaServerLauncher.Models;

public static class CommandLineParser
{
    public static bool IsAbsolutePath(string path) =>
        System.IO.Path.IsPathRooted(path) || IsWindowsPath(path);

    public static bool IsWindowsPath(string path) =>
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        || path.StartsWith(@"\\", StringComparison.Ordinal);

    public static string FileName(string path) =>
        System.IO.Path.GetFileName(IsWindowsPath(path) ? path.Replace('\\', '/') : path);

    public static bool IsFlag(string token)
    {
        if (string.IsNullOrEmpty(token) || token[0] != '-')
            return false;

        if (token.Length < 2)
            return true;

        char next = token[1];
        if (char.IsDigit(next) || next == '.')
            return false;

        return true;
    }

    public static string NormalizeSpecialCharacters(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;

        var result = new StringBuilder(input.Length);
        char quote = '\0';
        bool path = false;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c is '"' or '\'')
            {
                if (quote == '\0') quote = c;
                else if (quote == c) { quote = '\0'; path = false; }
            }
            if (quote == '\0' && char.IsWhiteSpace(c)) path = false;
            if (i + 2 < input.Length && char.IsAsciiLetter(c) && input[i + 1] == ':' && input[i + 2] is '\\' or '/')
                path = true;
            if (c == '\\' && i + 1 < input.Length)
            {
                if (input[i + 1] == '\\')
                {
                    if (i == 0 || char.IsWhiteSpace(input[i - 1]) || input[i - 1] is '"' or '\'')
                    {
                        path = true;
                        result.Append('\\');
                    }
                    i++;
                }
                else if (!path && input[i + 1] is 't' or 'n' or 'r')
                {
                    c = ' ';
                    i++;
                }
            }
            result.Append(c is '\t' or '\r' or '\n' ? ' ' : c);
        }
        return result.ToString();
    }

    public static List<string> ParseArguments(string args)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(args))
            return result;

        var sb = new StringBuilder();
        bool inQuotes = false;
        char? quoteChar = null;

        for (int i = 0; i < args.Length; i++)
        {
            char c = args[i];
            
            if (inQuotes && c == '\\' && i + 1 < args.Length)
            {
                char nextC = args[i + 1];
                if (nextC == '"' || nextC == '\\')
                {
                    sb.Append(c);
                    sb.Append(nextC);
                    i++;
                    continue;
                }
            }

            if (!inQuotes && (c == '"' || c == '\''))
            {
                inQuotes = true;
                quoteChar = c;
            }
            else if (inQuotes && c == quoteChar)
            {
                inQuotes = false;
                quoteChar = null;
            }
            else if (!inQuotes && (c == ' ' || c == '\t'))
            {
                if (sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length > 0)
            result.Add(sb.ToString());

        return result;
    }

    public static Dictionary<string, string?> GetArgumentValues(List<string> args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];

            if (IsFlag(arg))
            {
                if (i + 1 < args.Count && !IsFlag(args[i + 1]))
                {
                    result[arg] = args[i + 1];
                    i++;
                }
                else
                {
                    result[arg] = null;
                }
            }
        }

        return result;
    }

    public static HashSet<string> GetArgumentFlags(List<string> args)
    {
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        
        foreach (var arg in args)
        {
            if (IsFlag(arg))
            {
                flags.Add(arg);
            }
        }
        
        return flags;
    }
}