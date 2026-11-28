using System.Globalization;

namespace DoomLauncher.WinUI.Services;

public static partial class MapBrowserService
{
    private static MapDocument ReadUdmf(string text, string name, string entry, bool doomGame, CancellationToken token)
    {
        var lexer = new UdmfLexer(text);
        var vertices = new List<MapVertex>();
        var lines = new List<MapLine>();
        var things = 0;
        var monsters = 0;
        var items = 0;
        var sectors = 0;
        var secrets = 0;
        while (lexer.Next() is { IsEnd: false } kind)
        {
            token.ThrowIfCancellationRequested();
            var delimiter = lexer.Next();
            if (delimiter.Syntax == '=')
            {
                ReadValue(ref lexer);
                continue;
            }
            if (delimiter.Syntax != '{')
                throw new InvalidDataException("Invalid UDMF block.");

            var vertex = kind.Is("vertex");
            var line = kind.Is("linedef");
            var thing = kind.Is("thing");
            var sector = kind.Is("sector");
            double x = 0, y = 0;
            int start = -1, end = -1, type = 0, special = 0;
            bool twoSided = false, secret = false;
            while (lexer.Next() is { Syntax: not '}' } key)
            {
                if (key.IsEnd || lexer.Next().Syntax != '=')
                    throw new InvalidDataException("Invalid UDMF assignment.");
                var value = ReadValue(ref lexer);
                if (vertex && key.Is("x")) x = ReadNumber(value.Value);
                if (vertex && key.Is("y")) y = ReadNumber(value.Value);
                if (line && key.Is("v1")) start = ReadInteger(value.Value);
                if (line && key.Is("v2")) end = ReadInteger(value.Value);
                if (line && key.Is("twosided")) twoSided = value.Is("true");
                if (thing && key.Is("type")) type = ReadInteger(value.Value);
                if (sector && key.Is("special")) special = ReadInteger(value.Value);
                if (sector && key.Is("secret")) secret = value.Is("true");
            }
            if (vertex) vertices.Add(new(x, y));
            if (line) lines.Add(new(start, end, twoSided));
            if (thing)
            {
                things++;
                if (doomGame && DoomMonsters.Contains(type)) monsters++;
                if (doomGame && DoomItems.Contains(type)) items++;
            }
            if (sector)
            {
                sectors++;
                if (secret || special == 9) secrets++;
            }
        }
        if (lines.Any(line => line.Start < 0 || line.End < 0 || line.Start >= vertices.Count || line.End >= vertices.Count))
            throw new InvalidDataException("Invalid UDMF vertex reference.");
        return new(name, name, entry, "UDMF", vertices, lines, things, sectors,
            doomGame ? monsters : null, doomGame ? items : null, secrets);
    }

    private static UdmfToken ReadValue(ref UdmfLexer lexer)
    {
        var value = lexer.Next();
        if (value.Syntax != '\0' || value.IsEnd || lexer.Next().Syntax != ';')
            throw new InvalidDataException("Invalid UDMF assignment.");
        return value;
    }

    private static double ReadNumber(ReadOnlySpan<char> text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        double.IsFinite(value) && Math.Abs(value) <= 1e9
            ? value : throw new InvalidDataException("Invalid UDMF number.");

    private static int ReadInteger(ReadOnlySpan<char> text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
            return hex;
        var number = ReadNumber(text);
        if (number != Math.Truncate(number))
            throw new InvalidDataException("Invalid UDMF integer.");
        return (int)number;
    }

    private readonly ref struct UdmfToken(ReadOnlySpan<char> value, char syntax = '\0', bool isEnd = false)
    {
        public ReadOnlySpan<char> Value { get; } = value;
        public char Syntax { get; } = syntax;
        public bool IsEnd { get; } = isEnd;
        public bool Is(string candidate) => Syntax == '\0' && Value.Equals(candidate, StringComparison.OrdinalIgnoreCase);
    }

    private ref struct UdmfLexer(ReadOnlySpan<char> text)
    {
        private readonly ReadOnlySpan<char> input = text;
        private int _position = 0;

        public UdmfToken Next()
        {
            while (_position < input.Length)
            {
                var start = _position++;
                var current = input[start];
                if (char.IsWhiteSpace(current))
                    continue;
                if (current == '/' && _position < input.Length)
                {
                    if (input[_position] == '/')
                    {
                        var end = input[_position..].IndexOfAny('\r', '\n');
                        _position = end < 0 ? input.Length : _position + end;
                        continue;
                    }
                    if (input[_position] == '*')
                    {
                        var end = input[(_position + 1)..].IndexOf("*/", StringComparison.Ordinal);
                        if (end < 0)
                            throw new InvalidDataException("Incomplete UDMF comment.");
                        _position += end + 3;
                        continue;
                    }
                }
                if (current is '{' or '}' or '=' or ';')
                    return new(default, current);
                if (current == '"')
                {
                    while (_position < input.Length)
                    {
                        var index = _position++;
                        if (input[index] == '"')
                            return new(input[(start + 1)..index]);
                        if (input[index] == '\\' && _position < input.Length)
                            _position++;
                    }
                    throw new InvalidDataException("Incomplete UDMF string.");
                }
                while (_position < input.Length && !char.IsWhiteSpace(input[_position]) &&
                    input[_position] is not ('{' or '}' or '=' or ';' or '"' or '/'))
                    _position++;
                return new(input[start.._position]);
            }
            return new(default, isEnd: true);
        }
    }
}
