using System;
using System.Globalization;
using System.Text;

namespace CalcCommander
{
    public sealed class EvalResult
    {
        public bool Ok { get; init; }
        public double Value { get; init; }
        public string Error { get; init; } = string.Empty;

        public static EvalResult Success(double value) => new EvalResult { Ok = true, Value = value };

        public static EvalResult Failure(string error) => new EvalResult { Ok = false, Error = error };
    }

    public static class CalculatorEngine
    {
        private sealed class CalcException : Exception
        {
            public CalcException(string message) : base(message)
            {
            }
        }

        public static EvalResult Evaluate(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return EvalResult.Failure("Enter an expression");
            }

            try
            {
                var parser = new Parser(Normalize(raw));
                double value = parser.ParseAll();
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return EvalResult.Failure("Result is not a finite number");
                }

                return EvalResult.Success(value);
            }
            catch (CalcException ex)
            {
                return EvalResult.Failure(ex.Message);
            }
            catch (Exception)
            {
                return EvalResult.Failure("Invalid expression");
            }
        }

        public static string Normalize(string input)
        {
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                switch (c)
                {
                    case '\u00D7':
                    case 'x':
                    case 'X':
                        sb.Append('*');
                        break;
                    case '\u00F7':
                    case '\u2215':
                        sb.Append('/');
                        break;
                    case '\u2212':
                    case '\u2013':
                    case '\u2014':
                        sb.Append('-');
                        break;
                    case ',':
                    case '_':
                        // thousands separators / digit grouping are ignored
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }

        public static string FormatNumber(double value)
        {
            if (value == 0)
            {
                return "0";
            }

            string general = value.ToString("G12", CultureInfo.InvariantCulture);
            if (general.IndexOf('E') >= 0 || general.IndexOf('e') >= 0)
            {
                return general;
            }

            if (decimal.TryParse(general, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed))
            {
                if (parsed == 0m)
                {
                    return "0";
                }

                string formatted = parsed.ToString("#,##0.############", CultureInfo.InvariantCulture);
                return formatted.StartsWith("-0", StringComparison.Ordinal) && parsed != 0m ? formatted : formatted;
            }

            return general;
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;
            private int _depth;

            public Parser(string text)
            {
                _text = text;
            }

            private char Current => _pos < _text.Length ? _text[_pos] : '\0';

            private void SkipWhitespace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                {
                    _pos++;
                }
            }

            private bool Match(char c)
            {
                SkipWhitespace();
                if (Current == c)
                {
                    _pos++;
                    return true;
                }

                return false;
            }

            public double ParseAll()
            {
                double value = ParseExpression();
                SkipWhitespace();
                if (_pos < _text.Length)
                {
                    throw new CalcException("Unexpected '" + Current + "' at position " + (_pos + 1));
                }

                return value;
            }

            private double ParseExpression()
            {
                double left = ParseTerm();
                while (true)
                {
                    SkipWhitespace();
                    if (Match('+'))
                    {
                        left += ParseTerm();
                    }
                    else if (Match('-'))
                    {
                        left -= ParseTerm();
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private double ParseTerm()
            {
                double left = ParseUnary();
                while (true)
                {
                    SkipWhitespace();
                    if (Match('*'))
                    {
                        left *= ParseUnary();
                    }
                    else if (Match('/'))
                    {
                        double right = ParseUnary();
                        if (right == 0)
                        {
                            throw new CalcException("Can't divide by zero");
                        }

                        left /= right;
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private double ParseUnary()
            {
                SkipWhitespace();
                if (Match('+'))
                {
                    return ParseUnary();
                }

                if (Match('-'))
                {
                    return -ParseUnary();
                }

                return ParsePower();
            }

            private double ParsePower()
            {
                double left = ParsePrimary();
                SkipWhitespace();
                if (Match('^'))
                {
                    double right = ParseUnary();
                    return Math.Pow(left, right);
                }

                return left;
            }

            private double ParsePrimary()
            {
                SkipWhitespace();
                if (Match('('))
                {
                    _depth++;
                    if (_depth > 64)
                    {
                        throw new CalcException("Too many nested parentheses");
                    }

                    double value = ParseExpression();
                    _depth--;
                    if (!Match(')'))
                    {
                        throw new CalcException("Missing ')'");
                    }

                    return value;
                }

                if (char.IsDigit(Current) || Current == '.')
                {
                    return ParseNumber();
                }

                if (char.IsLetter(Current))
                {
                    return ParseIdentifier();
                }

                if (_pos >= _text.Length)
                {
                    throw new CalcException("Expression is incomplete");
                }

                throw new CalcException("Unexpected '" + Current + "' at position " + (_pos + 1));
            }

            private double ParseNumber()
            {
                int start = _pos;
                bool hasDigits = false;
                while (char.IsDigit(Current))
                {
                    hasDigits = true;
                    _pos++;
                }

                if (Current == '.')
                {
                    _pos++;
                    while (char.IsDigit(Current))
                    {
                        hasDigits = true;
                        _pos++;
                    }
                }

                if (!hasDigits)
                {
                    throw new CalcException("Invalid number");
                }

                if (Current == 'e' || Current == 'E')
                {
                    int save = _pos;
                    _pos++;
                    if (Current == '+' || Current == '-')
                    {
                        _pos++;
                    }

                    if (char.IsDigit(Current))
                    {
                        while (char.IsDigit(Current))
                        {
                            _pos++;
                        }
                    }
                    else
                    {
                        _pos = save;
                    }
                }

                string token = _text.Substring(start, _pos - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    throw new CalcException("Invalid number '" + token + "'");
                }

                return value;
            }

            private double ParseIdentifier()
            {
                int start = _pos;
                while (char.IsLetter(Current))
                {
                    _pos++;
                }

                string name = _text.Substring(start, _pos - start).ToLowerInvariant();
                SkipWhitespace();

                if (Current == '(')
                {
                    _pos++;
                    _depth++;
                    if (_depth > 64)
                    {
                        throw new CalcException("Too many nested parentheses");
                    }

                    double arg = ParseExpression();
                    _depth--;
                    if (!Match(')'))
                    {
                        throw new CalcException("Missing ')' after " + name + "(...)");
                    }

                    switch (name)
                    {
                        case "sqrt":
                            if (arg < 0)
                            {
                                throw new CalcException("Can't take sqrt of a negative number");
                            }

                            return Math.Sqrt(arg);
                        case "abs":
                            return Math.Abs(arg);
                        case "round":
                            return Math.Round(arg, MidpointRounding.AwayFromZero);
                        case "floor":
                            return Math.Floor(arg);
                        case "ceil":
                            return Math.Ceiling(arg);
                        case "ln":
                            if (arg <= 0)
                            {
                                throw new CalcException("ln needs a positive number");
                            }

                            return Math.Log(arg);
                        case "log":
                            if (arg <= 0)
                            {
                                throw new CalcException("log needs a positive number");
                            }

                            return Math.Log10(arg);
                        case "sin":
                            return Math.Sin(arg);
                        case "cos":
                            return Math.Cos(arg);
                        case "tan":
                            return Math.Tan(arg);
                        default:
                            throw new CalcException("Unknown function '" + name + "'");
                    }
                }

                switch (name)
                {
                    case "pi":
                        return Math.PI;
                    case "e":
                        return Math.E;
                    default:
                        throw new CalcException("Unknown name '" + name + "'");
                }
            }
        }
    }
}
