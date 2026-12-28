using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Nerosoft.Euonia.Core.Tests;

/// <summary>
/// 资源本地化护栏：确保各模块的 resx 均包含 9 种文化、键集合一致、占位符一致，
/// 且英文（中性）资源不残留中日韩文字。
/// </summary>
public sealed partial class ResourceLocalizationGuardTests
{
	private static readonly string[] _cultures =
	[
		string.Empty,
		".de",
		".es",
		".fr",
		".ja",
		".ko",
		".zh-CN",
		".zh-HK",
		".zh-TW"
	];

	[Fact]
	public void All_Module_Resources_Should_Be_Complete_And_Consistent()
	{
		var sourceDirectory = FindSourceDirectory();
		if (sourceDirectory is null)
		{
			Assert.Skip("Source directory was not found; resource guard runs from the repository test host only.");
			return;
		}

		var issues = new List<string>();
		var resourceFiles = Directory.EnumerateFiles(sourceDirectory, "Resources.resx", SearchOption.AllDirectories)
		                             .Where(path => path.Contains($"{Path.DirectorySeparatorChar}Properties{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
		                             .ToArray();

		Assert.NotEmpty(resourceFiles);

		foreach (var neutralPath in resourceFiles)
		{
			var directory = Path.GetDirectoryName(neutralPath)!;
			var neutral = ReadResources(neutralPath);
			if (neutral.Count == 0)
			{
				continue;
			}

			foreach (var culture in _cultures)
			{
				var path = Path.Combine(directory, $"Resources{culture}.resx");
				if (!File.Exists(path))
				{
					issues.Add($"Missing culture file: {path}");
					continue;
				}

				var localized = ReadResources(path);
				foreach (var key in neutral.Keys)
				{
					if (!localized.TryGetValue(key, out var value))
					{
						issues.Add($"{path}: missing key {key}");
						continue;
					}

					if (string.IsNullOrWhiteSpace(value))
					{
						issues.Add($"{path}: empty value for {key}");
					}

					if (CountPlaceholders(value) != CountPlaceholders(neutral[key]))
					{
						issues.Add($"{path}: placeholder count mismatch for {key}");
					}
				}

				if (culture.Length == 0)
				{
					foreach (var pair in localized)
					{
						if (CjkRegex().IsMatch(pair.Value))
						{
							issues.Add($"{path}: neutral resource {pair.Key} contains CJK characters");
						}
					}
				}
			}
		}

		Assert.True(issues.Count == 0, string.Join(Environment.NewLine, issues.Take(50)));
	}

	private static string? FindSourceDirectory()
	{
		var directory = new DirectoryInfo(AppContext.BaseDirectory);
		while (directory is not null)
		{
			var candidate = Path.Combine(directory.FullName, "Source");
			if (Directory.Exists(candidate))
			{
				return candidate;
			}

			directory = directory.Parent;
		}

		return null;
	}

	private static Dictionary<string, string> ReadResources(string path)
	{
		var result = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var data in XDocument.Load(path).Root!.Elements("data"))
		{
			var name = data.Attribute("name")?.Value;
			if (string.IsNullOrEmpty(name) || !name.StartsWith("IDS_", StringComparison.Ordinal))
			{
				continue;
			}

			result[name] = data.Element("value")?.Value ?? string.Empty;
		}

		return result;
	}

	private static int CountPlaceholders(string value) => PlaceholderRegex().Matches(value).Count;

	[GeneratedRegex(@"\{\d+(?:[^}]*)\}", RegexOptions.CultureInvariant)]
	private static partial Regex PlaceholderRegex();

	[GeneratedRegex(@"[\u4e00-\u9fff\u3040-\u30ff\uac00-\ud7af]", RegexOptions.CultureInvariant)]
	private static partial Regex CjkRegex();
}
