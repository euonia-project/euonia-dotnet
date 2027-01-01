using System.Globalization;
using System.Reflection;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 表示 lambda 表达式文本解析或求值失败的基类异常。
/// </summary>
internal abstract class LambdaExpressionException : Exception
{
	/// <summary>
	/// 初始化 <see cref="LambdaExpressionException"/> 类的新实例。
	/// </summary>
	/// <param name="message">描述失败原因的消息。</param>
	protected LambdaExpressionException(string message)
		: base(message)
	{
	}
}

/// <summary>
/// 表示 lambda 表达式文本存在语法错误。
/// </summary>
internal sealed class LambdaExpressionSyntaxException : LambdaExpressionException
{
	/// <summary>
	/// 初始化 <see cref="LambdaExpressionSyntaxException"/> 类的新实例。
	/// </summary>
	/// <param name="message">描述语法错误的消息。</param>
	public LambdaExpressionSyntaxException(string message)
		: base(message)
	{
	}
}

/// <summary>
/// 表示 lambda 表达式求值过程中发生错误。
/// </summary>
internal sealed class LambdaExpressionEvaluationException : LambdaExpressionException
{
	/// <summary>
	/// 初始化 <see cref="LambdaExpressionEvaluationException"/> 类的新实例。
	/// </summary>
	/// <param name="message">描述求值错误的消息。</param>
	public LambdaExpressionEvaluationException(string message)
		: base(message)
	{
	}
}

/// <summary>
/// 将 lambda 表达式文本解析并编译为可执行的验证委托。
/// </summary>
internal static class LambdaExpressionCompiler
{
	/// <summary>
	/// 解析并编译 lambda 表达式文本。
	/// </summary>
	/// <param name="text">lambda 表达式文本，例如 <c>x => x.Length &gt;= 3</c> 或 <c>(value, ctx) =&gt; ...</c>。</param>
	/// <returns>接收待验证值与验证上下文并返回表达式结果的委托。</returns>
	/// <exception cref="LambdaExpressionSyntaxException">表达式文本为空、缺少参数或存在语法错误。</exception>
	public static Func<object?, ValidationContext, object?> Compile(string text)
	{
		var parser = new LambdaTextParser(text);
		var (parameters, body) = parser.ParseLambda();
		var firstParameter = parameters[0];
		var secondParameter = parameters.Count > 1 ? parameters[1] : null;

		return (value, context) =>
		{
			var variables = new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				[firstParameter] = value
			};

			if (secondParameter is not null)
			{
				variables[secondParameter] = context;
			}

			try
			{
				return body.Evaluate(variables);
			}
			catch (LambdaExpressionException)
			{
				throw;
			}
			catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
			{
				throw new LambdaExpressionEvaluationException(exception.Message);
			}
		};
	}
}

/// <summary>
/// 将 lambda 表达式文本解析为参数列表与表达式节点树。
/// </summary>
internal sealed class LambdaTextParser
{
	private readonly List<Token> _tokens = new();
	private int _position;

	/// <summary>
	/// 初始化 <see cref="LambdaTextParser"/> 类的新实例并完成词法分析。
	/// </summary>
	/// <param name="text">要解析的 lambda 表达式文本。</param>
	/// <exception cref="LambdaExpressionSyntaxException">表达式文本为空、缺少 <c>=&gt;</c>、参数列表非法或包含非法标记。</exception>
	public LambdaTextParser(string text)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		var arrowIndex = text.IndexOf("=>", StringComparison.Ordinal);
		if (arrowIndex < 0)
		{
			throw Syntax("Lambda expression must contain '=>'.");
		}

		var header = text[..arrowIndex].Trim();
		var bodyText = text[(arrowIndex + 2)..].Trim();
		if (header.Length == 0)
		{
			throw Syntax("Lambda expression must declare a parameter.");
		}

		if (bodyText.Length == 0)
		{
			throw Syntax("Lambda expression body cannot be empty.");
		}

		Parameters = ParseParameters(header);
		Tokenize(bodyText);
		_tokens.Add(new Token(TokenKind.End, string.Empty, null));
	}

	private List<string> Parameters { get; }

	/// <summary>
	/// 解析表达式主体并确保所有标记均已消费。
	/// </summary>
	/// <returns>参数名称列表与根表达式节点。</returns>
	/// <exception cref="LambdaExpressionSyntaxException">表达式存在语法错误或包含多余标记。</exception>
	public (List<string> Parameters, LambdaExpressionNode Body) ParseLambda()
	{
		var body = ParseExpression();
		if (Current.Kind != TokenKind.End)
		{
			throw Syntax($"Unexpected token '{Current.Text}'.");
		}

		return (Parameters, body);
	}

	private Token Current => _tokens[_position];

	private List<string> ParseParameters(string header)
	{
		var inner = header;
		if (header.StartsWith('('))
		{
			if (!header.EndsWith(')'))
			{
				throw Syntax("Lambda parameter list is not closed.");
			}

			inner = header[1..^1];
		}
		else if (header.Contains(','))
		{
			throw Syntax("Multiple lambda parameters must be enclosed in parentheses.");
		}

		var parts = inner.Split(',');
		if (parts.Length is < 1 or > 2)
		{
			throw Syntax("Lambda expression must declare one or two parameters.");
		}

		var result = new List<string>(parts.Length);
		foreach (var part in parts)
		{
			var name = part.Trim();
			if (!IsIdentifier(name))
			{
				throw Syntax($"Invalid parameter name '{name}'.");
			}

			if (result.Contains(name, StringComparer.Ordinal))
			{
				throw Syntax($"Duplicate parameter name '{name}'.");
			}

			result.Add(name);
		}

		return result;
	}

	private static bool IsIdentifier(string text)
	{
		if (text.Length == 0 || !(char.IsLetter(text[0]) || text[0] == '_'))
		{
			return false;
		}

		for (var index = 1; index < text.Length; index++)
		{
			var character = text[index];
			if (!(char.IsLetterOrDigit(character) || character == '_'))
			{
				return false;
			}
		}

		return true;
	}

	private void Tokenize(string text)
	{
		var index = 0;
		while (index < text.Length)
		{
			var character = text[index];
			if (char.IsWhiteSpace(character))
			{
				index++;
				continue;
			}

			if (char.IsLetter(character) || character == '_')
			{
				var start = index++;
				while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
				{
					index++;
				}

				_tokens.Add(new Token(TokenKind.Identifier, text[start..index], null));
				continue;
			}

			if (char.IsDigit(character))
			{
				ReadNumber(text, ref index);
				continue;
			}

			if (character == '"')
			{
				ReadString(text, ref index);
				continue;
			}

			if (character == '\'')
			{
				ReadChar(text, ref index);
				continue;
			}

			if (index + 1 < text.Length)
			{
				var pair = text.Substring(index, 2);
				if (pair is "&&" or "||" or "==" or "!=" or "<=" or ">=" or "??")
				{
					_tokens.Add(new Token(TokenKind.Operator, pair, null));
					index += 2;
					continue;
				}
			}

			if ("<>+-*/%!().,[]?:".Contains(character))
			{
				_tokens.Add(new Token(TokenKind.Operator, character.ToString(), null));
				index++;
				continue;
			}

			throw Syntax($"Unexpected character '{character}' at position {index}.");
		}
	}

	private void ReadNumber(string text, ref int index)
	{
		var start = index;
		var hasDot = false;
		var hasExponent = false;

		while (index < text.Length && char.IsDigit(text[index]))
		{
			index++;
		}

		if (index + 1 < text.Length && text[index] == '.' && char.IsDigit(text[index + 1]))
		{
			hasDot = true;
			index++;
			while (index < text.Length && char.IsDigit(text[index]))
			{
				index++;
			}
		}

		if (index < text.Length && (text[index] == 'e' || text[index] == 'E'))
		{
			var exponentStart = index++;
			if (index < text.Length && (text[index] == '+' || text[index] == '-'))
			{
				index++;
			}

			var digitsStart = index;
			while (index < text.Length && char.IsDigit(text[index]))
			{
				index++;
			}

			if (index > digitsStart)
			{
				hasExponent = true;
			}
			else
			{
				index = exponentStart;
			}
		}

		var suffix = '\0';
		if (index < text.Length && "mMdDfFlL".Contains(text[index]))
		{
			suffix = char.ToLowerInvariant(text[index]);
			index++;
		}

		var raw = text[start..index];
		var numberText = suffix == '\0' ? raw : raw[..^1];
		object value;

		if (suffix == 'd' || suffix == 'f' || hasExponent)
		{
			if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
			{
				throw Syntax($"Invalid number '{raw}'.");
			}

			value = doubleValue;
		}
		else if (suffix == 'm' || hasDot)
		{
			if (!decimal.TryParse(numberText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var decimalValue))
			{
				throw Syntax($"Invalid number '{raw}'.");
			}

			value = decimalValue;
		}
		else
		{
			if (!long.TryParse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longValue))
			{
				throw Syntax($"Invalid number '{raw}'.");
			}

			value = longValue;
		}

		_tokens.Add(new Token(TokenKind.Number, raw, value));
	}

	private void ReadString(string text, ref int index)
	{
		var start = index++;
		var builder = new StringBuilder();

		while (index < text.Length)
		{
			var character = text[index++];
			if (character == '"')
			{
				_tokens.Add(new Token(TokenKind.String, text[start..index], builder.ToString()));
				return;
			}

			if (character == '\\')
			{
				builder.Append(ReadEscape(text, ref index));
			}
			else
			{
				builder.Append(character);
			}
		}

		throw Syntax("Unterminated string literal.");
	}

	private void ReadChar(string text, ref int index)
	{
		var start = index++;
		if (index >= text.Length)
		{
			throw Syntax("Unterminated character literal.");
		}

		char value;
		if (text[index] == '\\')
		{
			index++;
			value = ReadEscape(text, ref index);
		}
		else
		{
			value = text[index++];
		}

		if (index >= text.Length || text[index] != '\'')
		{
			throw Syntax("Unterminated character literal.");
		}

		index++;
		_tokens.Add(new Token(TokenKind.Char, text[start..index], value));
	}

	private static char ReadEscape(string text, ref int index)
	{
		if (index >= text.Length)
		{
			throw Syntax("Unterminated escape sequence.");
		}

		var escape = text[index++];
		return escape switch
		{
			'\\' => '\\',
			'"' => '"',
			'\'' => '\'',
			'0' => '\0',
			'n' => '\n',
			'r' => '\r',
			't' => '\t',
			'u' => ReadUnicodeEscape(text, ref index),
			_ => throw Syntax($"Unsupported escape sequence '\\{escape}'.")
		};
	}

	private static char ReadUnicodeEscape(string text, ref int index)
	{
		if (index + 4 > text.Length)
		{
			throw Syntax("Incomplete Unicode escape sequence.");
		}

		var hex = text.Substring(index, 4);
		if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
		{
			throw Syntax($"Invalid Unicode escape sequence '\\u{hex}'.");
		}

		index += 4;
		return (char)code;
	}

	private LambdaExpressionNode ParseExpression() => ParseConditional();

	private LambdaExpressionNode ParseConditional()
	{
		var condition = ParseNullCoalescing();
		if (Match("?"))
		{
			var whenTrue = ParseExpression();
			Expect(":");
			var whenFalse = ParseConditional();
			return new ConditionalNode(condition, whenTrue, whenFalse);
		}

		return condition;
	}

	private LambdaExpressionNode ParseNullCoalescing()
	{
		var left = ParseOr();
		while (Match("??"))
		{
			left = new BinaryNode(BinaryLambdaOperator.Coalesce, left, ParseOr());
		}

		return left;
	}

	private LambdaExpressionNode ParseOr()
	{
		var left = ParseAnd();
		while (Match("||"))
		{
			left = new BinaryNode(BinaryLambdaOperator.OrElse, left, ParseAnd());
		}

		return left;
	}

	private LambdaExpressionNode ParseAnd()
	{
		var left = ParseEquality();
		while (Match("&&"))
		{
			left = new BinaryNode(BinaryLambdaOperator.AndAlso, left, ParseEquality());
		}

		return left;
	}

	private LambdaExpressionNode ParseEquality()
	{
		var left = ParseRelational();
		while (true)
		{
			if (Match("=="))
			{
				left = new BinaryNode(BinaryLambdaOperator.Equal, left, ParseRelational());
			}
			else if (Match("!="))
			{
				left = new BinaryNode(BinaryLambdaOperator.NotEqual, left, ParseRelational());
			}
			else
			{
				return left;
			}
		}
	}

	private LambdaExpressionNode ParseRelational()
	{
		var left = ParseAdditive();
		while (true)
		{
			if (Match("<"))
			{
				left = new BinaryNode(BinaryLambdaOperator.LessThan, left, ParseAdditive());
			}
			else if (Match("<="))
			{
				left = new BinaryNode(BinaryLambdaOperator.LessThanOrEqual, left, ParseAdditive());
			}
			else if (Match(">"))
			{
				left = new BinaryNode(BinaryLambdaOperator.GreaterThan, left, ParseAdditive());
			}
			else if (Match(">="))
			{
				left = new BinaryNode(BinaryLambdaOperator.GreaterThanOrEqual, left, ParseAdditive());
			}
			else
			{
				return left;
			}
		}
	}

	private LambdaExpressionNode ParseAdditive()
	{
		var left = ParseMultiplicative();
		while (true)
		{
			if (Match("+"))
			{
				left = new BinaryNode(BinaryLambdaOperator.Add, left, ParseMultiplicative());
			}
			else if (Match("-"))
			{
				left = new BinaryNode(BinaryLambdaOperator.Subtract, left, ParseMultiplicative());
			}
			else
			{
				return left;
			}
		}
	}

	private LambdaExpressionNode ParseMultiplicative()
	{
		var left = ParseUnary();
		while (true)
		{
			if (Match("*"))
			{
				left = new BinaryNode(BinaryLambdaOperator.Multiply, left, ParseUnary());
			}
			else if (Match("/"))
			{
				left = new BinaryNode(BinaryLambdaOperator.Divide, left, ParseUnary());
			}
			else if (Match("%"))
			{
				left = new BinaryNode(BinaryLambdaOperator.Modulo, left, ParseUnary());
			}
			else
			{
				return left;
			}
		}
	}

	private LambdaExpressionNode ParseUnary()
	{
		if (Match("!"))
		{
			return new UnaryNode(UnaryLambdaOperator.Not, ParseUnary());
		}

		if (Match("-"))
		{
			return new UnaryNode(UnaryLambdaOperator.Negate, ParseUnary());
		}

		if (Match("+"))
		{
			return new UnaryNode(UnaryLambdaOperator.Plus, ParseUnary());
		}

		return ParsePostfix();
	}

	private LambdaExpressionNode ParsePostfix()
	{
		var node = ParsePrimary();
		while (true)
		{
			if (Match("."))
			{
				var name = ExpectIdentifier();
				if (Match("("))
				{
					node = new MethodCallNode(node, name, ParseArguments());
				}
				else
				{
					node = new MemberAccessNode(node, name);
				}
			}
			else if (Match("["))
			{
				var index = ParseExpression();
				Expect("]");
				node = new IndexNode(node, index);
			}
			else
			{
				return node;
			}
		}
	}

	private List<LambdaExpressionNode> ParseArguments()
	{
		var arguments = new List<LambdaExpressionNode>();
		if (Match(")"))
		{
			return arguments;
		}

		do
		{
			arguments.Add(ParseExpression());
		}
		while (Match(","));

		Expect(")");
		return arguments;
	}

	private LambdaExpressionNode ParsePrimary()
	{
		if (Current.Kind == TokenKind.Identifier)
		{
			var name = Next().Text;
			return name switch
			{
				"true" => new ConstantNode(true),
				"false" => new ConstantNode(false),
				"null" => new ConstantNode(null),
				_ => new VariableNode(name)
			};
		}

		if (Current.Kind is TokenKind.Number or TokenKind.String or TokenKind.Char)
		{
			return new ConstantNode(Next().Value);
		}

		if (Match("("))
		{
			var expression = ParseExpression();
			Expect(")");
			return expression;
		}

		throw Syntax($"Unexpected token '{Current.Text}'.");
	}

	private Token Next()
	{
		return _tokens[_position++];
	}

	private bool Match(string text)
	{
		if (Current.Kind == TokenKind.Operator && Current.Text == text)
		{
			_position++;
			return true;
		}

		return false;
	}

	private void Expect(string text)
	{
		if (!Match(text))
		{
			throw Syntax($"Expected '{text}' but found '{Current.Text}'.");
		}
	}

	private string ExpectIdentifier()
	{
		if (Current.Kind != TokenKind.Identifier)
		{
			throw Syntax($"Expected identifier but found '{Current.Text}'.");
		}

		return Next().Text;
	}

	private static LambdaExpressionSyntaxException Syntax(string message)
	{
		return new LambdaExpressionSyntaxException(message);
	}

	private enum TokenKind
	{
		Identifier,
		Number,
		String,
		Char,
		Operator,
		End
	}

	private sealed record Token(TokenKind Kind, string Text, object? Value);
}

/// <summary>
/// 表示 lambda 表达式语法树中的可求值节点。
/// </summary>
internal abstract class LambdaExpressionNode
{
	/// <summary>
	/// 在指定变量环境中对节点求值。
	/// </summary>
	/// <param name="variables">参数名到参数值的映射。</param>
	/// <returns>节点求值结果。</returns>
	/// <exception cref="LambdaExpressionEvaluationException">求值过程中发生错误。</exception>
	public abstract object? Evaluate(IReadOnlyDictionary<string, object?> variables);
}

/// <summary>
/// 表示字面量常量节点。
/// </summary>
internal sealed class ConstantNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="ConstantNode"/> 类的新实例。
	/// </summary>
	/// <param name="value">要返回的常量值。</param>
	public ConstantNode(object? value)
	{
		Value = value;
	}

	private object? Value { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables) => Value;
}

/// <summary>
/// 表示变量引用节点。
/// </summary>
internal sealed class VariableNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="VariableNode"/> 类的新实例。
	/// </summary>
	/// <param name="name">要引用的变量名称。</param>
	public VariableNode(string name)
	{
		Name = name;
	}

	private string Name { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		if (variables.TryGetValue(Name, out var value))
		{
			return value;
		}

		throw new LambdaExpressionEvaluationException($"Unknown identifier '{Name}'.");
	}
}

/// <summary>
/// 表示成员访问节点，例如 <c>x.Length</c>。
/// </summary>
internal sealed class MemberAccessNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="MemberAccessNode"/> 类的新实例。
	/// </summary>
	/// <param name="target">成员访问的目标表达式节点。</param>
	/// <param name="memberName">要访问的属性或字段名称。</param>
	public MemberAccessNode(LambdaExpressionNode target, string memberName)
	{
		Target = target;
		MemberName = memberName;
	}

	private LambdaExpressionNode Target { get; }

	private string MemberName { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		var target = Target.Evaluate(variables);
		if (target is null)
		{
			throw new LambdaExpressionEvaluationException($"Cannot access member '{MemberName}' on null.");
		}

		var type = target.GetType();
		var property = type.GetProperty(MemberName, BindingFlags.Instance | BindingFlags.Public);
		if (property is not null && property.GetIndexParameters().Length == 0)
		{
			return property.GetValue(target);
		}

		var field = type.GetField(MemberName, BindingFlags.Instance | BindingFlags.Public);
		if (field is not null)
		{
			return field.GetValue(target);
		}

		throw new LambdaExpressionEvaluationException($"Member '{MemberName}' was not found on type '{type.Name}'.");
	}
}

/// <summary>
/// 表示方法调用节点，例如 <c>x.StartsWith("SO-")</c>。
/// </summary>
internal sealed class MethodCallNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="MethodCallNode"/> 类的新实例。
	/// </summary>
	/// <param name="target">方法调用的目标表达式节点。</param>
	/// <param name="methodName">要调用的方法名称。</param>
	/// <param name="arguments">方法参数表达式节点列表。</param>
	public MethodCallNode(LambdaExpressionNode target, string methodName, List<LambdaExpressionNode> arguments)
	{
		Target = target;
		MethodName = methodName;
		Arguments = arguments;
	}

	private LambdaExpressionNode Target { get; }

	private string MethodName { get; }

	private List<LambdaExpressionNode> Arguments { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		var target = Target.Evaluate(variables);
		if (target is null)
		{
			throw new LambdaExpressionEvaluationException($"Cannot call method '{MethodName}' on null.");
		}

		var arguments = new object?[Arguments.Count];
		for (var index = 0; index < Arguments.Count; index++)
		{
			arguments[index] = Arguments[index].Evaluate(variables);
		}

		var type = target.GetType();
		MethodInfo? bestMethod = null;
		object?[]? bestArguments = null;
		var bestScore = int.MaxValue;

		foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
		{
			if (method.Name != MethodName || method.IsGenericMethodDefinition)
			{
				continue;
			}

			var parameters = method.GetParameters();
			if (parameters.Length != arguments.Length)
			{
				continue;
			}

			var converted = new object?[parameters.Length];
			var score = 0;
			var compatible = true;
			for (var index = 0; index < parameters.Length; index++)
			{
				if (!TryConvertArgument(arguments[index], parameters[index].ParameterType, out converted[index]))
				{
					compatible = false;
					break;
				}

				score += ScoreArgument(arguments[index], parameters[index].ParameterType);
			}

			if (compatible && score < bestScore)
			{
				bestMethod = method;
				bestArguments = converted;
				bestScore = score;
				if (score == 0)
				{
					break;
				}
			}
		}

		if (bestMethod is null)
		{
			throw new LambdaExpressionEvaluationException($"Method '{MethodName}' with {arguments.Length} argument(s) was not found on type '{type.Name}'.");
		}

		try
		{
			return bestMethod.Invoke(target, bestArguments);
		}
		catch (TargetInvocationException exception) when (exception.InnerException is not null)
		{
			throw new LambdaExpressionEvaluationException(exception.InnerException.Message);
		}
	}

	private static int ScoreArgument(object? value, Type targetType)
	{
		if (value is null)
		{
			return 1;
		}

		var type = value.GetType();
		if (type == targetType)
		{
			return 0;
		}

		if (targetType.IsAssignableFrom(type))
		{
			return 1;
		}

		if (Nullable.GetUnderlyingType(targetType) == type || LambdaExpressionOperations.IsNumericType(targetType))
		{
			return 2;
		}

		return 3;
	}

	private static bool TryConvertArgument(object? value, Type targetType, out object? converted)
	{
		var underlying = Nullable.GetUnderlyingType(targetType);
		var effectiveType = underlying ?? targetType;
		if (value is null)
		{
			converted = null;
			return !effectiveType.IsValueType || underlying is not null;
		}

		if (effectiveType.IsInstanceOfType(value))
		{
			converted = value;
			return true;
		}

		if (effectiveType.IsEnum && value is string text && Enum.TryParse(effectiveType, text, true, out var parsed))
		{
			converted = parsed;
			return true;
		}

		if (LambdaExpressionOperations.IsNumeric(value) && LambdaExpressionOperations.IsNumericType(effectiveType))
		{
			try
			{
				converted = Convert.ChangeType(value, effectiveType, CultureInfo.InvariantCulture);
				return true;
			}
			catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
			{
				converted = null;
				return false;
			}
		}

		converted = null;
		return false;
	}
}

/// <summary>
/// 表示索引访问节点，例如 <c>x[0]</c>。
/// </summary>
internal sealed class IndexNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="IndexNode"/> 类的新实例。
	/// </summary>
	/// <param name="target">索引访问的目标表达式节点。</param>
	/// <param name="index">索引表达式节点。</param>
	public IndexNode(LambdaExpressionNode target, LambdaExpressionNode index)
	{
		Target = target;
		Index = index;
	}

	private LambdaExpressionNode Target { get; }

	private LambdaExpressionNode Index { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		var target = Target.Evaluate(variables);
		var index = Index.Evaluate(variables);
		if (target is null)
		{
			throw new LambdaExpressionEvaluationException("Cannot apply an indexer to null.");
		}

		if (target is string text)
		{
			var stringIndex = ConvertToInt32(index);
			if (stringIndex < 0 || stringIndex >= text.Length)
			{
				throw new LambdaExpressionEvaluationException($"Index {stringIndex} is out of range for string of length {text.Length}.");
			}

			return text[stringIndex];
		}

		if (target is Array array)
		{
			var arrayIndex = ConvertToInt32(index);
			if (arrayIndex < 0 || arrayIndex >= array.Length)
			{
				throw new LambdaExpressionEvaluationException($"Index {arrayIndex} is out of range for array of length {array.Length}.");
			}

			return array.GetValue(arrayIndex);
		}

		if (target is IList list)
		{
			var listIndex = ConvertToInt32(index);
			if (listIndex < 0 || listIndex >= list.Count)
			{
				throw new LambdaExpressionEvaluationException($"Index {listIndex} is out of range for collection of count {list.Count}.");
			}

			return list[listIndex];
		}

		if (target is IDictionary dictionary)
		{
			if (index is null || !dictionary.Contains(index))
			{
				throw new LambdaExpressionEvaluationException($"Key '{index}' was not found in the dictionary.");
			}

			return dictionary[index];
		}

		var indexer = target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
			.FirstOrDefault(property => property.Name == "Item" && property.GetIndexParameters().Length == 1);
		if (indexer is not null)
		{
			var parameterType = indexer.GetIndexParameters()[0].ParameterType;
			if (TryConvertIndexValue(index, parameterType, out var converted))
			{
				try
				{
					return indexer.GetValue(target, new[] { converted });
				}
				catch (TargetInvocationException exception) when (exception.InnerException is not null)
				{
					throw new LambdaExpressionEvaluationException(exception.InnerException.Message);
				}
			}
		}

		throw new LambdaExpressionEvaluationException($"Type '{target.GetType().Name}' does not support indexing with the supplied argument.");
	}

	private static int ConvertToInt32(object? value)
	{
		if (value is null || !LambdaExpressionOperations.IsNumeric(value))
		{
			throw new LambdaExpressionEvaluationException("Index must be a numeric value.");
		}

		return Convert.ToInt32(value, CultureInfo.InvariantCulture);
	}

	private static bool TryConvertIndexValue(object? value, Type targetType, out object? converted)
	{
		if (value is null)
		{
			converted = null;
			return !targetType.IsValueType || Nullable.GetUnderlyingType(targetType) is not null;
		}

		if (targetType.IsInstanceOfType(value))
		{
			converted = value;
			return true;
		}

		if (LambdaExpressionOperations.IsNumeric(value) && LambdaExpressionOperations.IsNumericType(targetType))
		{
			converted = Convert.ChangeType(value, Nullable.GetUnderlyingType(targetType) ?? targetType, CultureInfo.InvariantCulture);
			return true;
		}

		converted = null;
		return false;
	}
}

/// <summary>
/// 表示二元运算节点。
/// </summary>
internal sealed class BinaryNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="BinaryNode"/> 类的新实例。
	/// </summary>
	/// <param name="operator">二元运算符。</param>
	/// <param name="left">左操作数表达式节点。</param>
	/// <param name="right">右操作数表达式节点。</param>
	public BinaryNode(BinaryLambdaOperator @operator, LambdaExpressionNode left, LambdaExpressionNode right)
	{
		Operator = @operator;
		Left = left;
		Right = right;
	}

	private BinaryLambdaOperator Operator { get; }

	private LambdaExpressionNode Left { get; }

	private LambdaExpressionNode Right { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		switch (Operator)
		{
			case BinaryLambdaOperator.AndAlso:
				return RequireBoolean(Left.Evaluate(variables), "&&") && RequireBoolean(Right.Evaluate(variables), "&&");
			case BinaryLambdaOperator.OrElse:
				return RequireBoolean(Left.Evaluate(variables), "||") || RequireBoolean(Right.Evaluate(variables), "||");
			case BinaryLambdaOperator.Coalesce:
				return Left.Evaluate(variables) ?? Right.Evaluate(variables);
		}

		var left = Left.Evaluate(variables);
		var right = Right.Evaluate(variables);
		return Operator switch
		{
			BinaryLambdaOperator.Equal => LambdaExpressionOperations.AreEqual(left, right),
			BinaryLambdaOperator.NotEqual => !LambdaExpressionOperations.AreEqual(left, right),
			BinaryLambdaOperator.LessThan => LambdaExpressionOperations.Compare(left, right) < 0,
			BinaryLambdaOperator.LessThanOrEqual => LambdaExpressionOperations.Compare(left, right) <= 0,
			BinaryLambdaOperator.GreaterThan => LambdaExpressionOperations.Compare(left, right) > 0,
			BinaryLambdaOperator.GreaterThanOrEqual => LambdaExpressionOperations.Compare(left, right) >= 0,
			BinaryLambdaOperator.Add => LambdaExpressionOperations.Add(left, right),
			BinaryLambdaOperator.Subtract => LambdaExpressionOperations.Arithmetic(left, right, BinaryLambdaOperator.Subtract),
			BinaryLambdaOperator.Multiply => LambdaExpressionOperations.Arithmetic(left, right, BinaryLambdaOperator.Multiply),
			BinaryLambdaOperator.Divide => LambdaExpressionOperations.Arithmetic(left, right, BinaryLambdaOperator.Divide),
			BinaryLambdaOperator.Modulo => LambdaExpressionOperations.Arithmetic(left, right, BinaryLambdaOperator.Modulo),
			_ => throw new LambdaExpressionEvaluationException($"Unsupported operator '{Operator}'.")
		};
	}

	private static bool RequireBoolean(object? value, string @operator)
	{
		if (value is bool result)
		{
			return result;
		}

		throw new LambdaExpressionEvaluationException($"Operator '{@operator}' requires boolean operands.");
	}
}

/// <summary>
/// 表示一元运算节点。
/// </summary>
internal sealed class UnaryNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="UnaryNode"/> 类的新实例。
	/// </summary>
	/// <param name="operator">一元运算符。</param>
	/// <param name="operand">操作数表达式节点。</param>
	public UnaryNode(UnaryLambdaOperator @operator, LambdaExpressionNode operand)
	{
		Operator = @operator;
		Operand = operand;
	}

	private UnaryLambdaOperator Operator { get; }

	private LambdaExpressionNode Operand { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		var value = Operand.Evaluate(variables);
		return Operator switch
		{
			UnaryLambdaOperator.Not => value is bool boolean
				? !boolean
				: throw new LambdaExpressionEvaluationException("Operator '!' requires a boolean operand."),
			UnaryLambdaOperator.Negate => LambdaExpressionOperations.Negate(value),
			UnaryLambdaOperator.Plus => LambdaExpressionOperations.IsNumeric(value)
				? value
				: throw new LambdaExpressionEvaluationException("Operator '+' requires a numeric operand."),
			_ => throw new LambdaExpressionEvaluationException($"Unsupported operator '{Operator}'.")
		};
	}
}

/// <summary>
/// 表示条件（三元）运算节点。
/// </summary>
internal sealed class ConditionalNode : LambdaExpressionNode
{
	/// <summary>
	/// 初始化 <see cref="ConditionalNode"/> 类的新实例。
	/// </summary>
	/// <param name="condition">条件表达式节点。</param>
	/// <param name="whenTrue">条件为真时求值的表达式节点。</param>
	/// <param name="whenFalse">条件为假时求值的表达式节点。</param>
	public ConditionalNode(LambdaExpressionNode condition, LambdaExpressionNode whenTrue, LambdaExpressionNode whenFalse)
	{
		Condition = condition;
		WhenTrue = whenTrue;
		WhenFalse = whenFalse;
	}

	private LambdaExpressionNode Condition { get; }

	private LambdaExpressionNode WhenTrue { get; }

	private LambdaExpressionNode WhenFalse { get; }

	/// <inheritdoc/>
	public override object? Evaluate(IReadOnlyDictionary<string, object?> variables)
	{
		var condition = Condition.Evaluate(variables);
		if (condition is not bool boolean)
		{
			throw new LambdaExpressionEvaluationException("The condition of '?:' must be boolean.");
		}

		return boolean ? WhenTrue.Evaluate(variables) : WhenFalse.Evaluate(variables);
	}
}

/// <summary>
/// 指定 lambda 表达式支持的二元运算符。
/// </summary>
internal enum BinaryLambdaOperator
{
	Add,
	Subtract,
	Multiply,
	Divide,
	Modulo,
	Equal,
	NotEqual,
	LessThan,
	LessThanOrEqual,
	GreaterThan,
	GreaterThanOrEqual,
	AndAlso,
	OrElse,
	Coalesce
}

/// <summary>
/// 指定 lambda 表达式支持的一元运算符。
/// </summary>
internal enum UnaryLambdaOperator
{
	Not,
	Negate,
	Plus
}

/// <summary>
/// 提供 lambda 表达式求值所需的比较与算术运算。
/// </summary>
internal static class LambdaExpressionOperations
{
	/// <summary>
	/// 判断值是否为数值类型。
	/// </summary>
	/// <param name="value">要判断的值。</param>
	/// <returns>值为数值类型时返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
	public static bool IsNumeric(object? value)
	{
		return value is not null && IsNumericType(value.GetType());
	}

	/// <summary>
	/// 判断类型是否为数值类型，可为可空数值类型。
	/// </summary>
	/// <param name="type">要判断的类型。</param>
	/// <returns>类型为数值类型时返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
	public static bool IsNumericType(Type type)
	{
		var effectiveType = Nullable.GetUnderlyingType(type) ?? type;
		return Type.GetTypeCode(effectiveType) is TypeCode.SByte
			or TypeCode.Byte
			or TypeCode.Int16
			or TypeCode.UInt16
			or TypeCode.Int32
			or TypeCode.UInt32
			or TypeCode.Int64
			or TypeCode.UInt64
			or TypeCode.Single
			or TypeCode.Double
			or TypeCode.Decimal;
	}

	/// <summary>
	/// 判断两个值是否相等，数值类型按数值比较，字符串按序数比较。
	/// </summary>
	/// <param name="left">左操作数。</param>
	/// <param name="right">右操作数。</param>
	/// <returns>两个值相等时返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
	public static bool AreEqual(object? left, object? right)
	{
		if (left is null || right is null)
		{
			return left is null && right is null;
		}

		if (IsNumeric(left) && IsNumeric(right))
		{
			return CompareNumeric(left, right) == 0;
		}

		if (left is string leftString && right is string rightString)
		{
			return string.Equals(leftString, rightString, StringComparison.Ordinal);
		}

		if (left.GetType() == right.GetType() && left is IComparable comparable)
		{
			return comparable.CompareTo(right) == 0;
		}

		return Equals(left, right);
	}

	/// <summary>
	/// 比较两个非空值的大小。
	/// </summary>
	/// <param name="left">左操作数。</param>
	/// <param name="right">右操作数。</param>
	/// <returns>小于 0 表示左值较小，0 表示相等，大于 0 表示左值较大。</returns>
	/// <exception cref="LambdaExpressionEvaluationException">值中存在 null 或两个值无法比较。</exception>
	public static int Compare(object? left, object? right)
	{
		if (left is null || right is null)
		{
			throw new LambdaExpressionEvaluationException("Cannot compare null values with ordering operators.");
		}

		if (IsNumeric(left) && IsNumeric(right))
		{
			return CompareNumeric(left, right);
		}

		if (left is string leftString && right is string rightString)
		{
			return string.CompareOrdinal(leftString, rightString);
		}

		if (left is IComparable comparable && (left.GetType() == right.GetType() || left.GetType().IsAssignableFrom(right.GetType())))
		{
			return comparable.CompareTo(right);
		}

		throw new LambdaExpressionEvaluationException($"Values of type '{left.GetType().Name}' and '{right.GetType().Name}' cannot be compared.");
	}

	/// <summary>
	/// 计算加法；任一操作数为字符串时执行字符串拼接。
	/// </summary>
	/// <param name="left">左操作数。</param>
	/// <param name="right">右操作数。</param>
	/// <returns>相加或拼接后的结果。</returns>
	/// <exception cref="LambdaExpressionEvaluationException">操作数不是数值且未涉及字符串。</exception>
	public static object Add(object? left, object? right)
	{
		if (left is string || right is string)
		{
			return string.Concat(ToStringValue(left), ToStringValue(right));
		}

		return Arithmetic(left, right, BinaryLambdaOperator.Add);
	}

	/// <summary>
	/// 执行算术二元运算。
	/// </summary>
	/// <param name="left">左操作数。</param>
	/// <param name="right">右操作数。</param>
	/// <param name="operator">加减乘除或取模运算符。</param>
	/// <returns>算术运算结果。</returns>
	/// <exception cref="LambdaExpressionEvaluationException">操作数不是数值、运算符不受支持或除数为零。</exception>
	public static object Arithmetic(object? left, object? right, BinaryLambdaOperator @operator)
	{
		if (!IsNumeric(left) || !IsNumeric(right))
		{
			throw new LambdaExpressionEvaluationException($"Operator '{@operator}' requires numeric operands.");
		}

		if (UsesDouble(left, right))
		{
			var leftValue = Convert.ToDouble(left, CultureInfo.InvariantCulture);
			var rightValue = Convert.ToDouble(right, CultureInfo.InvariantCulture);
			return @operator switch
			{
				BinaryLambdaOperator.Add => leftValue + rightValue,
				BinaryLambdaOperator.Subtract => leftValue - rightValue,
				BinaryLambdaOperator.Multiply => leftValue * rightValue,
				BinaryLambdaOperator.Divide => leftValue / rightValue,
				BinaryLambdaOperator.Modulo => leftValue % rightValue,
				_ => throw new LambdaExpressionEvaluationException($"Unsupported operator '{@operator}'.")
			};
		}

		if (UsesDecimal(left, right))
		{
			var leftValue = Convert.ToDecimal(left, CultureInfo.InvariantCulture);
			var rightValue = Convert.ToDecimal(right, CultureInfo.InvariantCulture);
			return @operator switch
			{
				BinaryLambdaOperator.Add => leftValue + rightValue,
				BinaryLambdaOperator.Subtract => leftValue - rightValue,
				BinaryLambdaOperator.Multiply => leftValue * rightValue,
				BinaryLambdaOperator.Divide => leftValue / rightValue,
				BinaryLambdaOperator.Modulo => leftValue % rightValue,
				_ => throw new LambdaExpressionEvaluationException($"Unsupported operator '{@operator}'.")
			};
		}

		var leftInteger = Convert.ToInt64(left, CultureInfo.InvariantCulture);
		var rightInteger = Convert.ToInt64(right, CultureInfo.InvariantCulture);
		return @operator switch
		{
			BinaryLambdaOperator.Add => leftInteger + rightInteger,
			BinaryLambdaOperator.Subtract => leftInteger - rightInteger,
			BinaryLambdaOperator.Multiply => leftInteger * rightInteger,
			BinaryLambdaOperator.Divide => leftInteger / rightInteger,
			BinaryLambdaOperator.Modulo => leftInteger % rightInteger,
			_ => throw new LambdaExpressionEvaluationException($"Unsupported operator '{@operator}'.")
		};
	}

	/// <summary>
	/// 对数值执行一元取负运算。
	/// </summary>
	/// <param name="value">要取负的数值。</param>
	/// <returns>取负后的数值。</returns>
	/// <exception cref="LambdaExpressionEvaluationException"><paramref name="value"/> 不是数值。</exception>
	public static object Negate(object? value)
	{
		if (!IsNumeric(value))
		{
			throw new LambdaExpressionEvaluationException("Operator '-' requires a numeric operand.");
		}

		if (IsDouble(value))
		{
			return -Convert.ToDouble(value, CultureInfo.InvariantCulture);
		}

		if (IsDecimal(value))
		{
			return -Convert.ToDecimal(value, CultureInfo.InvariantCulture);
		}

		return -Convert.ToInt64(value, CultureInfo.InvariantCulture);
	}

	private static int CompareNumeric(object left, object right)
	{
		if (UsesDouble(left, right))
		{
			return Convert.ToDouble(left, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(right, CultureInfo.InvariantCulture));
		}

		if (UsesDecimal(left, right))
		{
			return Convert.ToDecimal(left, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(right, CultureInfo.InvariantCulture));
		}

		return Convert.ToInt64(left, CultureInfo.InvariantCulture).CompareTo(Convert.ToInt64(right, CultureInfo.InvariantCulture));
	}

	private static bool UsesDouble(object? left, object? right)
	{
		return IsFloating(left) || IsFloating(right);
	}

	private static bool UsesDecimal(object? left, object? right)
	{
		return IsDecimal(left) || IsDecimal(right);
	}

	private static bool IsFloating(object? value)
	{
		return value is float or double;
	}

	private static bool IsDouble(object? value)
	{
		return value is float or double;
	}

	private static bool IsDecimal(object? value)
	{
		return value is decimal;
	}

	private static string ToStringValue(object? value)
	{
		return value is null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
	}
}
