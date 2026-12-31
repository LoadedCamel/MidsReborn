using System.Globalization;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Parses the two expression representations found in Omni exports. Recent client
/// fields are normally rendered as infix expressions, while a number of older/JIT
/// fields still contain the game's reverse-polish token stream.
/// </summary>
internal static class OmniExpressionParser
{
    private static readonly HashSet<string> LogicalNotOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        "!", "not"
    };

    private static readonly HashSet<string> ArithmeticUnaryOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        "neg", "negate", "abs"
    };

    private static readonly Dictionary<string, BinaryOperator> BinaryOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["||"] = new("||", 1),
        ["or"] = new("||", 1),
        ["&&"] = new("&&", 2),
        ["and"] = new("&&", 2),
        ["=="] = new("==", 3),
        ["eq"] = new("==", 3),
        ["!="] = new("!=", 3),
        ["ne"] = new("!=", 3),
        [">"] = new(">", 3),
        ["gt"] = new(">", 3),
        ["<"] = new("<", 3),
        ["lt"] = new("<", 3),
        [">="] = new(">=", 3),
        ["ge"] = new(">=", 3),
        ["<="] = new("<=", 3),
        ["le"] = new("<=", 3),
        ["+"] = new("+", 4),
        ["-"] = new("-", 4),
        ["*"] = new("*", 5),
        ["/"] = new("/", 5),
        ["%"] = new("%", 5),
        ["pow"] = new("pow", 5),
        ["min"] = new("min", 5),
        ["max"] = new("max", 5)
    };

    // Function arities are taken from eval.c, character_eval.c and
    // character_combat_eval.c, plus the provider extensions represented in the
    // current Omni exports. Keeping an explicit registry prevents an unknown
    // predicate from being accepted as a truthy symbol.
    private static readonly IReadOnlyDictionary<string, int> PostfixFunctions =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Owned?"] = 1,
            ["owned?"] = 1,
            ["BadgeOwned?"] = 1,
            ["TokenOwned?"] = 1,
            ["HasTag?"] = 1,
            ["Mode?"] = 1,
            ["mode?"] = 1,
            ["ToggleActive?"] = 1,
            ["CanActivate?"] = 1,
            ["ownPower?"] = 1,
            ["ownPowerNum?"] = 1,
            ["ProductOwned?"] = 1,
            ["productOwned?"] = 1,
            ["LoyaltyOwned?"] = 1,
            ["LoyaltyTierOwned?"] = 1,
            ["LoyaltyLevelOwned?"] = 1,
            ["Challenge?"] = 1,
            ["target.Challenge?"] = 1,
            ["source.ownPower?"] = 1,
            ["source.ownPowerNum?"] = 1,
            ["target.ownPower?"] = 1,
            ["target.ownPowerNum?"] = 1,
            ["owner.ownPower?"] = 1,
            ["owner.ownPowerNum?"] = 1,
            ["creator.ownPower?"] = 1,
            ["creator.ownPowerNum?"] = 1,
            ["source.Mode?"] = 1,
            ["target.Mode?"] = 1,
            ["source.TokenOwned?"] = 1,
            ["target.TokenOwned?"] = 1,
            ["source.Owned?"] = 1,
            ["target.Owned?"] = 1,
            ["source.HasTag?"] = 1,
            ["target.HasTag?"] = 1,
            ["source.ToggleActive?"] = 1,
            ["target.ToggleActive?"] = 1,
            ["source.LoyaltyOwned?"] = 1,
            ["target.LoyaltyOwned?"] = 1,
            ["source.LoyaltyTierOwned?"] = 1,
            ["target.LoyaltyTierOwned?"] = 1,
            ["source.LoyaltyLevelOwned?"] = 1,
            ["target.LoyaltyLevelOwned?"] = 1,
            ["source.ProductOwned?"] = 1,
            ["target.ProductOwned?"] = 1,
            ["TFChallenge.maxDefeats"] = 1,
            ["TFChallenge.timeLimit"] = 1,
            ["TFChallenge.disabledPowers"] = 1,

            ["rand"] = 0,
            ["now"] = 0,
            ["distance"] = 0,
            ["mapname>"] = 0,
            ["target.isFriend?"] = 0,
            ["target.isOutside?"] = 0,
            ["isPVPMap?"] = 0,
            ["isMissionMap?"] = 0,
            ["isArchitectMap?"] = 0,
            ["isTutorialMap?"] = 0,
            ["isVIP?"] = 0,
            ["isAccountInventoryLoaded?"] = 0,
            ["isAccountServerAvailable?"] = 0,
            ["source.isVIP?"] = 0,
            ["target.isVIP?"] = 0,
            ["source.isAccountInventoryLoaded?"] = 0,
            ["target.isAccountInventoryLoaded?"] = 0,
            ["source.isAccountServerAvailable?"] = 0,
            ["target.isAccountServerAvailable?"] = 0,
            ["atLevelCap?"] = 0,
            ["TFChallenge.noEnhancements"] = 0,
            ["TFChallenge.noSetBonuses"] = 0,
            ["TFChallenge.noInspirations"] = 0,
            ["TFChallenge.buffedEnemies"] = 0,
            ["TFChallenge.debuffedGroup"] = 0,
            ["source.MapTeamArea>"] = 0,
            ["target.MapTeamArea>"] = 0,

            // Character-combat value/predicate functions registered by SCORE
            // and OuroDev. Most consume one key or expected value.
            ["target.VillainName>"] = 1,
            ["source.VillainName>"] = 1,
            ["target.EventTime>"] = 1,
            ["source.EventTime>"] = 1,
            ["target.EventTimeSince>"] = 1,
            ["source.EventTimeSince>"] = 1,
            ["target.EventCount>"] = 1,
            ["source.EventCount>"] = 1,
            ["target.TeamSize>"] = 1,
            ["source.TeamSize>"] = 1,
            ["target.TokenVal>"] = 1,
            ["source.TokenVal>"] = 1,
            ["target.TokenTime>"] = 1,
            ["source.TokenTime>"] = 1,
            ["target.inVolume>"] = 1,
            ["source.inVolume>"] = 1,
            ["target.owner>"] = 1,
            ["source.owner>"] = 1,
            ["target.creator>"] = 1,
            ["source.creator>"] = 1,
            ["target.ArenaTeam>"] = 1,
            ["source.ArenaTeam>"] = 1,
            ["power.base>"] = 1,
            ["power.boosted>"] = 1,
            ["auth>"] = 1,
            ["system>"] = 1,
            ["ZoneEvent>"] = 1
        };

    private static readonly HashSet<string> PowerReferenceFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ownPower?", "ownPowerNum?", "source.ownPower?", "source.ownPowerNum?",
        "target.ownPower?", "target.ownPowerNum?", "owner.ownPower?", "owner.ownPowerNum?",
        "creator.ownPower?", "creator.ownPowerNum?", "ToggleActive?", "CanActivate?",
        "source.ToggleActive?", "target.ToggleActive?"
    };

    private static readonly HashSet<string> PropertyScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "target", "source", "owner", "creator", "char", "ent", "power", "power.base", "power.boosted",
        "boost", "BoostsSlotted", "PowerBoostsSlotted", "mapname", "maintarget", "auto", "mapvar", "arcvar",
        "ScriptMessage", "ZoneEvent", "auth", "system", "stat", "inVolume", "TeamSize"
    };

    private static readonly HashSet<string> PostfixContextScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "target", "source", "owner", "creator", "char", "ent", "power", "power.base", "power.boosted", "boost",
        "BoostsSlotted", "PowerBoostsSlotted", "ZoneEvent", "ScriptMessage", "auth", "system", "stat", "inVolume",
        "TeamSize", "maintarget"
    };

    private static readonly string[] ReportOnlyMarkers =
    [
        "isPVPMap?", "isMissionMap?", "isArchitectMap?", "isTutorialMap?", "mapname>",
        "ScriptMessage>", "ZoneEvent>", "mapvar>", "arcvar>", "MapTeamArea>", "TokenOwned?", "TokenTime>", "TokenVal>",
        "Owned?", "Loyalty", "ProductOwned?", "isVIP?", "isAccount", "Challenge?", "TFChallenge.",
        "owner>", "creator>", "VillainName>", "inVolume>", "enttype", "EventTime>", "rand", "now"
    ];

    public static ParsedOmniExpression Parse(string expression)
    {
        expression ??= string.Empty;
        var lexed = Lexer.Lex(expression);
        if (lexed.Errors.Count > 0)
        {
            return Complete(
                expression,
                DataValue.Null(),
                lexed.Errors);
        }

        if (lexed.Tokens.Count == 1) // End token only.
        {
            return Complete(expression, DataValue.Null(), []);
        }

        var infix = new InfixParser(lexed.Tokens).Parse();
        if (infix.Success)
        {
            return Complete(expression, infix.Tree, []);
        }

        // The client contains both forms. Only use the RPN parser when the infix
        // parser did not consume a complete expression, so a malformed infix
        // expression cannot be silently reinterpreted as an unrelated token list.
        var postfix = ParsePostfix(lexed.Tokens);
        if (postfix.Success)
        {
            return Complete(expression, postfix.Tree, []);
        }

        var errors = infix.Errors.Count <= postfix.Errors.Count
            ? infix.Errors
            : postfix.Errors;
        return Complete(expression, infix.Tree, errors);
    }

    private static ParsedOmniExpression Complete(
        string expression,
        DataValue tree,
        IEnumerable<string> errors)
    {
        var unsupported = errors
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var mode = unsupported.Length > 0
            ? EvaluationMode.Unsupported
            : ContainsTargetContext(tree, expression)
                ? EvaluationMode.TargetSimulation
                : ContainsReportOnlyContext(tree, expression)
                    ? EvaluationMode.ReportOnly
                    : EvaluationMode.Build;

        var powerReferences = ExtractPowerReferences(tree);

        return new ParsedOmniExpression(
            tree,
            mode,
            powerReferences,
            unsupported);
    }

    private static bool ContainsTargetContext(DataValue tree, string expression) =>
        ExpressionTerms(tree).Any(term =>
            term.StartsWith("target", StringComparison.OrdinalIgnoreCase) ||
            term.StartsWith("maintarget", StringComparison.OrdinalIgnoreCase) ||
            term.Equals("distance", StringComparison.OrdinalIgnoreCase)) ||
        expression.Contains(" target ", StringComparison.OrdinalIgnoreCase) ||
        expression.StartsWith("target ", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsReportOnlyContext(DataValue tree, string expression)
    {
        var terms = ExpressionTerms(tree).Append(expression);
        return terms.Any(term => ReportOnlyMarkers.Any(marker =>
            term.Contains(marker, StringComparison.OrdinalIgnoreCase)));
    }

    private static IReadOnlyList<string> ExtractPowerReferences(DataValue tree)
    {
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visit(tree, allowDirectPower: true);
        return references.Order(StringComparer.OrdinalIgnoreCase).ToArray();

        void Visit(DataValue node, bool allowDirectPower)
        {
            if (node.Kind != DataValueKind.Object) return;
            var nodeKind = ObjectText(node, "node");
            var operation = ObjectText(node, "operator");
            if (nodeKind.Equals("power", StringComparison.OrdinalIgnoreCase))
            {
                if (allowDirectPower)
                {
                    var value = ObjectText(node, "value");
                    if (IsPowerName(value)) references.Add(value);
                }
                return;
            }

            var operands = node.FindObjectProperty("operands")?.Items ?? [];
            if (nodeKind.Equals("context", StringComparison.OrdinalIgnoreCase))
            {
                // The operand of target>, source>, ZoneEvent>, and similar
                // accessors is a property/key, not a power identity.
                foreach (var operand in operands) Visit(operand, allowDirectPower: false);
                return;
            }

            if (nodeKind.Equals("call", StringComparison.OrdinalIgnoreCase))
            {
                var powerArguments = PowerReferenceFunctions.Contains(operation);
                foreach (var operand in operands)
                {
                    if (powerArguments)
                    {
                        var candidate = ObjectText(operand, "value");
                        if (IsPowerName(candidate)) references.Add(candidate);
                    }
                    Visit(operand, allowDirectPower: false);
                }
                return;
            }

            foreach (var operand in operands) Visit(operand, allowDirectPower);
        }
    }

    private static IEnumerable<string> ExpressionTerms(DataValue tree)
    {
        if (tree.Kind != DataValueKind.Object) yield break;
        foreach (var name in new[] { "operator", "value" })
        {
            var value = ObjectText(tree, name);
            if (!string.IsNullOrWhiteSpace(value)) yield return value;
        }
        foreach (var operand in tree.FindObjectProperty("operands")?.Items ?? [])
        foreach (var term in ExpressionTerms(operand))
            yield return term;
    }

    private static string ObjectText(DataValue value, string propertyName) =>
        value.FindObjectProperty(propertyName)?.StringOrEmpty() ?? string.Empty;

    private static ParseAttempt ParsePostfix(IReadOnlyList<Token> tokens)
    {
        var stack = new Stack<DataValue>();
        var errors = new List<string>();

        for (var tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
        {
            var token = tokens[tokenIndex];
            if (token.Kind == TokenKind.End) break;
            if (token.Kind is TokenKind.LeftParenthesis or TokenKind.RightParenthesis or TokenKind.Comma)
            {
                errors.Add($"Unexpected '{token.Text}' at position {token.Position} in postfix expression.");
                continue;
            }

            if (token.Kind == TokenKind.Operator && LogicalNotOperators.Contains(token.Text))
            {
                ApplyPostfixOperator(stack, errors, token, "unary", "!", 1);
                continue;
            }

            // The lexer leaves signs as operators so infix subtraction remains
            // unambiguous. In the provider's whitespace-delimited postfix form,
            // an adjacent sign and numeric token are one literal (for example
            // "-1.0" in Homecoming snipe magnitude expressions).
            if (token.Kind == TokenKind.Operator && token.Text is "+" or "-" &&
                tokenIndex + 1 < tokens.Count &&
                tokens[tokenIndex + 1].Kind == TokenKind.Number &&
                tokens[tokenIndex + 1].Position == token.Position + 1)
            {
                stack.Push(CreateNumber(token.Text + tokens[++tokenIndex].Text));
                continue;
            }

            if (token.Kind == TokenKind.Operator && ArithmeticUnaryOperators.Contains(token.Text))
            {
                ApplyPostfixOperator(stack, errors, token, "unary", token.Text.ToLowerInvariant(), 1);
                continue;
            }

            if (token.Kind == TokenKind.Operator && BinaryOperators.TryGetValue(token.Text, out var binary))
            {
                ApplyPostfixOperator(stack, errors, token, "binary", binary.CanonicalName, 2);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && token.Text.Equals("minmax", StringComparison.OrdinalIgnoreCase))
            {
                ApplyPostfixOperator(stack, errors, token, "ternary", "minmax", 3);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && token.Text.Equals("dup", StringComparison.OrdinalIgnoreCase))
            {
                if (stack.Count == 0)
                    errors.Add($"Operator '{token.Text}' at position {token.Position} needs 1 operand(s).");
                else
                    stack.Push(stack.Peek());
                continue;
            }

            // A few legacy client expressions render a scoped value accessor as
            // "Expected source.Field> eq" rather than the registered predicate
            // form. When a dotted accessor is immediately compared, preserve it
            // as a zero-input context value so the comparison has the intended
            // two operands. The raw expression remains available for provenance.
            if (token.Kind == TokenKind.Identifier && IsComparedValueAccessor(tokens, tokenIndex))
            {
                stack.Push(Node("context-value", token.Text[..^1]));
                continue;
            }

            if (token.Kind == TokenKind.Identifier && IsPostfixContextAccessor(token.Text))
            {
                ApplyPostfixOperator(
                    stack,
                    errors,
                    token,
                    "context",
                    token.Text[..^1].ToLowerInvariant(),
                    1);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && TryGetPostfixFunctionArity(token.Text, out var arity))
            {
                if (arity == 0)
                    stack.Push(Node("call", token.Text));
                else
                    ApplyPostfixOperator(stack, errors, token, "call", token.Text, arity);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && TryCreateCompactAccessor(token.Text, out var compactAccessor))
            {
                stack.Push(compactAccessor);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && LooksLikeFunction(token.Text))
            {
                errors.Add($"Unknown provider expression function '{token.Text}' at position {token.Position}.");
                continue;
            }

            stack.Push(CreateOperand(token));
        }

        if (errors.Count > 0 || stack.Count == 0)
        {
            if (stack.Count == 0 && errors.Count == 0) errors.Add("Expression did not produce a value.");
            return new ParseAttempt(false, stack.Count > 0 ? stack.Peek() : DataValue.Null(), errors);
        }

        // Some legacy requires arrays are a sequence of truthy expressions without
        // a final &&. Preserve that known list behavior explicitly.
        var operands = stack.Reverse().ToArray();
        var tree = operands.Length == 1
            ? operands[0]
            : Node("nary", "implicit-and", operands);
        return new ParseAttempt(true, tree, []);
    }

    private static void ApplyPostfixOperator(
        Stack<DataValue> stack,
        ICollection<string> errors,
        Token token,
        string nodeKind,
        string operation,
        int arity)
    {
        if (stack.Count < arity)
        {
            errors.Add($"Operator '{token.Text}' at position {token.Position} needs {arity} operand(s).");
            return;
        }

        var operands = new DataValue[arity];
        for (var index = arity - 1; index >= 0; index--)
        {
            operands[index] = stack.Pop();
        }
        stack.Push(Node(nodeKind, operation, operands));
    }

    private static bool IsPostfixContextAccessor(string token) =>
        token.EndsWith('>') &&
        !PostfixFunctions.TryGetValue(token, out var arity) &&
        PostfixContextScopes.Contains(token[..^1]);

    private static bool IsComparedValueAccessor(IReadOnlyList<Token> tokens, int tokenIndex)
    {
        var token = tokens[tokenIndex];
        if (!token.Text.EndsWith('>') || !token.Text.Contains('.') || tokenIndex + 1 >= tokens.Count)
            return false;
        var next = tokens[tokenIndex + 1];
        return next.Kind == TokenKind.Operator && BinaryOperators.TryGetValue(next.Text, out var comparison) &&
               comparison.Precedence == 3;
    }

    private static bool TryGetPostfixFunctionArity(string token, out int arity)
    {
        if (PostfixFunctions.TryGetValue(token, out arity)) return true;
        if (token.EndsWith(".TokenValue?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".TokenOwned?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".Owned?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".HasTag?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".Mode?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".ToggleActive?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".ownPower?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".ownPowerNum?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".LoyaltyOwned?", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith(".ProductOwned?", StringComparison.OrdinalIgnoreCase))
        {
            arity = 1;
            return true;
        }
        return false;
    }

    private static bool LooksLikeFunction(string token) =>
        token.EndsWith('?') || token.Contains('>') ||
        token.StartsWith("TFChallenge.", StringComparison.OrdinalIgnoreCase);

    private static DataValue CreateOperand(Token token) => token.Kind switch
    {
        TokenKind.Number => CreateNumber(token.Text),
        TokenKind.String => DataValue.FromObject(
        [
            new DataProperty { Name = "node", Value = DataValue.From("string") },
            new DataProperty { Name = "value", Value = DataValue.From(token.Text) }
        ]),
        _ => CreateIdentifier(token.Text)
    };

    private static DataValue CreateNumber(string text)
    {
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
        {
            return DataValue.FromObject(
            [
                new DataProperty { Name = "node", Value = DataValue.From("number") },
                new DataProperty { Name = "value", Value = DataValue.From(integer) }
            ]);
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return DataValue.FromObject(
            [
                new DataProperty { Name = "node", Value = DataValue.From("number") },
                new DataProperty { Name = "value", Value = DataValue.From(number) }
            ]);
        }
        return CreateSymbol(text);
    }

    private static DataValue CreateIdentifier(string token)
    {
        if (token.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return DataValue.FromObject(
            [
                new DataProperty { Name = "node", Value = DataValue.From("boolean") },
                new DataProperty { Name = "value", Value = DataValue.From(token.Equals("true", StringComparison.OrdinalIgnoreCase)) }
            ]);
        }

        if (token.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return DataValue.FromObject(
            [
                new DataProperty { Name = "node", Value = DataValue.From("null") },
                new DataProperty { Name = "value", Value = DataValue.Null() }
            ]);
        }

        if (TryCreateCompactAccessor(token, out var accessor)) return accessor;

        if (IsPowerName(token))
        {
            return DataValue.FromObject(
            [
                new DataProperty { Name = "node", Value = DataValue.From("power") },
                new DataProperty { Name = "value", Value = DataValue.From(token) }
            ]);
        }

        return CreateSymbol(token);
    }

    private static bool TryCreateCompactAccessor(string token, out DataValue value)
    {
        value = DataValue.Null();
        var separator = token.IndexOf('>');
        if (separator <= 0 || separator == token.Length - 1) return false;
        var operation = token[..(separator + 1)];
        var argument = token[(separator + 1)..];
        var registered = TryGetPostfixFunctionArity(operation, out var arity);
        var genericContext = PropertyScopes.Contains(operation[..^1]) ||
                             operation.EndsWith("Slotted>", StringComparison.OrdinalIgnoreCase);
        if (!registered && !genericContext) return false;
        if (registered && arity == 0)
        {
            // The infix renderer compacts a zero-input value accessor and its
            // expected value as `source.MapTeamArea>praetoria`. Make the implied
            // equality explicit in the AST.
            value = Node("binary", "==", Node("call", operation), CreateIdentifier(argument));
            return true;
        }
        value = Node(
            registered ? "call" : "context",
            registered ? operation : operation[..^1].ToLowerInvariant(),
            CreateIdentifier(argument));
        return true;
    }

    private static DataValue CreateSymbol(string token) => DataValue.FromObject(
    [
        new DataProperty { Name = "node", Value = DataValue.From("symbol") },
        new DataProperty { Name = "value", Value = DataValue.From(token) }
    ]);

    private static DataValue Node(string nodeKind, string operation, params DataValue[] operands) => DataValue.FromObject(
    [
        new DataProperty { Name = "node", Value = DataValue.From(nodeKind) },
        new DataProperty { Name = "operator", Value = DataValue.From(operation) },
        new DataProperty { Name = "operands", Value = DataValue.FromList(operands) }
    ]);

    private static bool IsPowerName(string token)
    {
        if (token.StartsWith('$') || token.StartsWith('@') || token.Contains('>') || token.Contains(':')) return false;
        var segments = token.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 3 && segments.All(segment =>
            segment.Length > 0 && (char.IsLetter(segment[0]) || segment[0] == '_') &&
            segment.All(character => char.IsLetterOrDigit(character) || character is '_' or '-'));
    }

    private sealed class InfixParser(IReadOnlyList<Token> tokens)
    {
        private readonly List<string> _errors = [];
        private int _index;

        public ParseAttempt Parse()
        {
            var tree = ParseExpression(1);
            if (_errors.Count == 0 && Current.Kind != TokenKind.End)
            {
                _errors.Add($"Unexpected token '{Current.Text}' at position {Current.Position}.");
            }
            return new ParseAttempt(_errors.Count == 0, tree, _errors);
        }

        private DataValue ParseExpression(int minimumPrecedence)
        {
            var left = ParsePrefix();
            while (_errors.Count == 0 &&
                   Current.Kind == TokenKind.Operator &&
                   BinaryOperators.TryGetValue(Current.Text, out var operation) &&
                   operation.Precedence >= minimumPrecedence)
            {
                Advance();
                var right = ParseExpression(operation.Precedence + 1);
                left = Node("binary", operation.CanonicalName, left, right);
            }
            return left;
        }

        private DataValue ParsePrefix()
        {
            var token = Current;
            if (token.Kind == TokenKind.Operator && LogicalNotOperators.Contains(token.Text))
            {
                Advance();
                // CoH renders a negated comparison as "!target>arch eq ...".
                // Logical NOT therefore binds through comparisons/arithmetic, but
                // stops before AND/OR.
                return Node("unary", "!", ParseExpression(3));
            }

            if (token.Kind == TokenKind.Operator && token.Text is "+" or "-")
            {
                Advance();
                return Node("unary", token.Text, ParseExpression(6));
            }

            if (token.Kind == TokenKind.Operator && ArithmeticUnaryOperators.Contains(token.Text))
            {
                Advance();
                return Node("unary", token.Text.ToLowerInvariant(), ParseExpression(6));
            }

            if (token.Kind == TokenKind.LeftParenthesis)
            {
                Advance();
                var nested = ParseExpression(1);
                if (Current.Kind != TokenKind.RightParenthesis)
                {
                    _errors.Add($"Expected ')' before position {Current.Position}.");
                    return nested;
                }
                Advance();
                return nested;
            }

            if (token.Kind is not (TokenKind.Identifier or TokenKind.Number or TokenKind.String))
            {
                _errors.Add($"Expected an expression at position {token.Position}, found '{token.Text}'.");
                return DataValue.Null();
            }

            Advance();
            if (token.Kind == TokenKind.Identifier && Current.Kind == TokenKind.LeftParenthesis)
            {
                return ParseCall(token);
            }
            if (token.Kind == TokenKind.Identifier && TryCreateCompactAccessor(token.Text, out var compactAccessor))
            {
                return compactAccessor;
            }
            if (token.Kind == TokenKind.Identifier && TryGetPostfixFunctionArity(token.Text, out var arity))
            {
                if (arity == 0) return Node("call", token.Text);
                _errors.Add($"Function '{token.Text}' at position {token.Position} requires {arity} argument(s).");
                return DataValue.Null();
            }
            if (token.Kind == TokenKind.Identifier && LooksLikeFunction(token.Text))
            {
                _errors.Add($"Unknown provider expression function '{token.Text}' at position {token.Position}.");
                return DataValue.Null();
            }
            return CreateOperand(token);
        }

        private DataValue ParseCall(Token name)
        {
            var isKnownFunction = TryGetPostfixFunctionArity(name.Text, out _);
            if (!isKnownFunction &&
                !name.Text.Equals("minmax", StringComparison.OrdinalIgnoreCase) &&
                !BinaryOperators.ContainsKey(name.Text))
            {
                _errors.Add($"Unknown provider expression function '{name.Text}' at position {name.Position}.");
            }
            Advance(); // '('
            var arguments = new List<DataValue>();
            if (Current.Kind != TokenKind.RightParenthesis)
            {
                while (true)
                {
                    arguments.Add(ParseExpression(1));
                    if (_errors.Count > 0) break;
                    if (Current.Kind != TokenKind.Comma) break;
                    Advance();
                }
            }

            if (Current.Kind != TokenKind.RightParenthesis)
            {
                _errors.Add($"Expected ')' after call '{name.Text}' before position {Current.Position}.");
            }
            else
            {
                Advance();
            }

            return Node("call", name.Text, arguments.ToArray());
        }

        private Token Current => tokens[Math.Min(_index, tokens.Count - 1)];
        private void Advance()
        {
            if (_index < tokens.Count - 1) _index++;
        }
    }

    private static class Lexer
    {
        public static LexResult Lex(string expression)
        {
            var tokens = new List<Token>();
            var errors = new List<string>();
            var index = 0;
            while (index < expression.Length)
            {
                if (char.IsWhiteSpace(expression[index]))
                {
                    index++;
                    continue;
                }

                var start = index;
                var current = expression[index];
                switch (current)
                {
                    case '(':
                        tokens.Add(new Token(TokenKind.LeftParenthesis, "(", index++));
                        continue;
                    case ')':
                        tokens.Add(new Token(TokenKind.RightParenthesis, ")", index++));
                        continue;
                    case ',':
                        tokens.Add(new Token(TokenKind.Comma, ",", index++));
                        continue;
                    case '\'' or '"':
                        tokens.Add(ReadString(expression, ref index, errors));
                        continue;
                }

                if (TryReadOperator(expression, ref index, out var operation))
                {
                    tokens.Add(new Token(TokenKind.Operator, operation, start));
                    continue;
                }

                var builder = new System.Text.StringBuilder();
                while (index < expression.Length)
                {
                    current = expression[index];
                    if (char.IsWhiteSpace(current) || current is '(' or ')' or ',' or '\'' or '"') break;

                    if (current == '>' && ShouldIncludeGreaterThan(expression, index, builder.ToString()))
                    {
                        builder.Append(current);
                        index++;
                        continue;
                    }

                    if (current == '%' && ShouldIncludePercent(expression, index, builder.Length))
                    {
                        builder.Append(current);
                        index++;
                        continue;
                    }

                    if (current == '-' && ShouldIncludeHyphen(expression, index, builder))
                    {
                        builder.Append(current);
                        index++;
                        continue;
                    }

                    var operatorIndex = index;
                    if (TryReadOperator(expression, ref operatorIndex, out _)) break;
                    builder.Append(current);
                    index++;
                }

                if (builder.Length == 0)
                {
                    errors.Add($"Unrecognized character '{expression[index]}' at position {index}.");
                    index++;
                    continue;
                }

                var text = builder.ToString();
                var kind = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                    ? TokenKind.Number
                    : BinaryOperators.ContainsKey(text) || LogicalNotOperators.Contains(text) || ArithmeticUnaryOperators.Contains(text)
                        ? TokenKind.Operator
                        : TokenKind.Identifier;
                tokens.Add(new Token(kind, text, start));
            }

            tokens.Add(new Token(TokenKind.End, string.Empty, expression.Length));
            return new LexResult(tokens, errors);
        }

        private static Token ReadString(string expression, ref int index, ICollection<string> errors)
        {
            var start = index;
            var quote = expression[index++];
            var builder = new System.Text.StringBuilder();
            var terminated = false;
            while (index < expression.Length)
            {
                var current = expression[index++];
                if (current == '\\' && index < expression.Length)
                {
                    var escaped = expression[index++];
                    builder.Append(escaped switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => escaped
                    });
                    continue;
                }
                if (current == quote)
                {
                    // SQL-style doubled quote, also emitted by a few legacy strings.
                    if (index < expression.Length && expression[index] == quote)
                    {
                        builder.Append(quote);
                        index++;
                        continue;
                    }
                    terminated = true;
                    break;
                }
                builder.Append(current);
            }
            if (!terminated) errors.Add($"Unterminated string literal at position {start}.");
            return new Token(TokenKind.String, builder.ToString(), start);
        }

        private static bool TryReadOperator(string expression, ref int index, out string operation)
        {
            operation = string.Empty;
            if (index >= expression.Length) return false;
            if (index + 1 < expression.Length)
            {
                var pair = expression.Substring(index, 2);
                if (pair is "&&" or "||" or "==" or "!=" or ">=" or "<=")
                {
                    operation = pair;
                    index += 2;
                    return true;
                }
            }

            if (expression[index] is '!' or '>' or '<' or '+' or '-' or '*' or '/' or '%')
            {
                operation = expression[index++].ToString();
                return true;
            }
            return false;
        }

        private static bool ShouldIncludeGreaterThan(string expression, int index, string currentWord)
        {
            if (string.IsNullOrEmpty(currentWord) || index + 1 < expression.Length && expression[index + 1] == '=') return false;
            var isScope = PropertyScopes.Contains(currentWord) ||
                          currentWord.StartsWith("target.", StringComparison.OrdinalIgnoreCase) ||
                          currentWord.StartsWith("source.", StringComparison.OrdinalIgnoreCase) ||
                          currentWord.StartsWith("owner.", StringComparison.OrdinalIgnoreCase) ||
                          currentWord.StartsWith("creator.", StringComparison.OrdinalIgnoreCase) ||
                          currentWord.StartsWith("power.", StringComparison.OrdinalIgnoreCase) ||
                          currentWord.EndsWith("Slotted", StringComparison.OrdinalIgnoreCase);
            if (!isScope) return false;

            // target> is also a unary context accessor in legacy postfix streams.
            if (index + 1 >= expression.Length || char.IsWhiteSpace(expression[index + 1])) return true;
            return expression[index + 1] is not ('=' or ')' or '(' or '&' or '|' or '+' or '-' or '*' or '/' or '%');
        }

        private static bool ShouldIncludePercent(string expression, int index, int currentLength) =>
            currentLength > 0 &&
            (index + 1 >= expression.Length || char.IsWhiteSpace(expression[index + 1]) || expression[index + 1] == ')');

        private static bool ShouldIncludeHyphen(string expression, int index, System.Text.StringBuilder currentWord) =>
            currentWord.Length > 0 &&
            (currentWord.ToString().Contains('.') || currentWord.ToString().Contains('>')) &&
            index + 1 < expression.Length &&
            (char.IsLetterOrDigit(expression[index + 1]) || expression[index + 1] == '_');
    }

    private sealed record ParseAttempt(
        bool Success,
        DataValue Tree,
        IReadOnlyList<string> Errors);

    private sealed record LexResult(IReadOnlyList<Token> Tokens, IReadOnlyList<string> Errors);
    private sealed record BinaryOperator(string CanonicalName, int Precedence);
    private readonly record struct Token(TokenKind Kind, string Text, int Position);

    private enum TokenKind
    {
        Identifier,
        Number,
        String,
        Operator,
        LeftParenthesis,
        RightParenthesis,
        Comma,
        End
    }
}

internal sealed record ParsedOmniExpression(
    DataValue Tree,
    EvaluationMode EvaluationMode,
    IReadOnlyList<string> PowerReferences,
    IReadOnlyList<string> UnsupportedTokens);
