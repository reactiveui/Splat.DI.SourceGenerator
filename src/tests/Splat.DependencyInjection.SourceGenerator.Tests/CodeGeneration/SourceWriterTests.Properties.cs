// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.CodeGeneration;

namespace Splat.DependencyInjection.SourceGenerator.Tests.CodeGeneration;

/// <summary>Property tests of the layout rules <see cref="SourceWriter"/> applies to any input.</summary>
public sealed partial class SourceWriterTests
{
    /// <summary>The deepest level the precomputed indentation table serves.</summary>
    private const int MaxLevel = SourceWriter.CachedIndentLevels - 1;

    /// <summary>The longest generated line, in characters.</summary>
    private const int MaxLineLength = 8;

    /// <summary>The most lines a generated block holds.</summary>
    private const int MaxLines = 6;

    /// <summary>The combined indentation of a namespace and a continuation inside it.</summary>
    private const int NamespaceAndContinuationLevels = 2;

    /// <summary>Printable text, including spaces, that holds no line break.</summary>
    private static readonly Gen<string> LineText = Gen.Char[' ', '~'].Array[0, MaxLineLength].Select(static chars => new string(chars));

    /// <summary>Mixed writing operations compose without adding whitespace or losing their starting level.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task MixedOperationsMatchLayoutModel() =>
        Gen.Select(Gen.Int[0, MaxLevel - NamespaceAndContinuationLevels], Gen.Select(Gen.Char.AlphaNumeric, Gen.Int[0, int.MaxValue]).Array[1, MaxLines])
            .SampleAsync(static async (depth, calls) =>
            {
                var writer = SourceWriter.Rent(Capacity).OpenNamespace("N");
                var expected = new StringBuilder("namespace N\n{\n");
                for (var level = 1; level <= depth; level++)
                {
                    _ = writer.OpenBlock();
                    _ = expected.Append(' ', level * SourceWriter.IndentWidth).Append("{\n");
                }

                var indent = new string(' ', (depth + 1) * SourceWriter.IndentWidth);
                var continuation = new string(' ', (depth + NamespaceAndContinuationLevels) * SourceWriter.IndentWidth);
                foreach (var (name, number) in calls)
                {
                    _ = writer.BlankLine().Append('f').Append('(').OpenContinuation();
                    _ = writer.Append(name).ArgumentSeparator().Append(number).CloseContinuation(");");
                    _ = writer.Append(name).Lines("a\r\n\nb");
                    _ = expected.Append(CultureInfo.InvariantCulture, $"\n{indent}f(\n{continuation}{name},\n{continuation}{number});\n{indent}{name}a\n\n{indent}b\n");
                }

                for (var level = depth; level > 0; level--)
                {
                    _ = writer.CloseBlockInline().Append(';').EndLine();
                    _ = expected.Append(' ', level * SourceWriter.IndentWidth).Append("};\n");
                }

                _ = writer.CloseBlock();
                _ = expected.Append("}\n");

                await Assert.That(writer.Level).IsEqualTo(0);
                await Assert.That(writer.ToStringAndReturn()).IsEqualTo(expected.ToString());
            });

    /// <summary>Empty writes leave a blank line empty and do not affect later text on the same line.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task EmptyWritesDoNotStartLine() =>
        Gen.Select(Gen.Int[1, MaxLevel], Gen.Char.AlphaNumeric).SampleAsync(static async (level, value) =>
        {
            var writer = SourceWriter.Rent(Capacity);
            for (var i = 0; i < level; i++)
            {
                _ = writer.Indent();
            }

            _ = writer.Line(string.Empty).Append(string.Empty).EndLine().Append(string.Empty).Append(value).EndLine();

            var indent = new string(' ', level * SourceWriter.IndentWidth);
            await Assert.That(writer.ToStringAndReturn()).IsEqualTo($"\n\n{indent}{value}\n");
        });

    /// <summary>A block of lines at any indentation level is written as the model says: content indented, empty lines empty, every line ended by <c>\n</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LinesMatchesLineByLineModel() =>
        Gen.Select(
            Gen.Int[0, MaxLevel],
            LineText.Array[0, MaxLines],
            Gen.Bool.Array[0, MaxLines],
            Gen.Bool).SampleAsync(static async (level, lines, crlf, terminated) =>
        {
            var block = new StringBuilder();
            var expected = new StringBuilder();
            var indent = new string(' ', level * SourceWriter.IndentWidth);
            for (var i = 0; i < lines.Length; i++)
            {
                var isLast = i == lines.Length - 1;
                var useCrLf = i < crlf.Length && crlf[i];
                _ = block.Append(lines[i]);
                if (!isLast || terminated)
                {
                    _ = block.Append(useCrLf ? "\r\n" : "\n");
                }

                // An unterminated empty last line is not a line at all.
                if (isLast && !terminated && lines[i].Length == 0)
                {
                    continue;
                }

                _ = expected.Append(lines[i].Length == 0 ? string.Empty : indent).Append(lines[i]).Append('\n');
            }

            var writer = SourceWriter.Rent(Capacity);
            for (var i = 0; i < level; i++)
            {
                _ = writer.Indent();
            }

            _ = writer.Lines(block.ToString());

            await Assert.That(writer.ToString()).IsEqualTo(expected.ToString());
            await Assert.That(writer.Level).IsEqualTo(level);
        });

    /// <summary>Lines written at random levels come out indented by exactly four spaces per level, and blank lines carry no whitespace.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LineIndentsByLevelAndBlankLinesStayEmpty() =>
        Gen.Select(Gen.Int[0, MaxLevel], Gen.Char.AlphaNumeric.Array[1, MaxLineLength].Select(static chars => new string(chars)), Gen.Bool)
            .Array[0, MaxLines]
            .SampleAsync(static async entries =>
            {
                var writer = SourceWriter.Rent(Capacity);
                var expected = new StringBuilder();
                var level = 0;
                foreach (var (target, text, blank) in entries)
                {
                    while (level < target)
                    {
                        _ = writer.Indent();
                        level++;
                    }

                    while (level > target)
                    {
                        _ = writer.Outdent();
                        level--;
                    }

                    if (blank)
                    {
                        _ = writer.BlankLine();
                        _ = expected.Append('\n');
                    }

                    _ = writer.Line(text);
                    _ = expected.Append(' ', target * SourceWriter.IndentWidth).Append(text).Append('\n');
                }

                await Assert.That(writer.ToString()).IsEqualTo(expected.ToString());
                await Assert.That(writer.Level).IsEqualTo(level);
            });

    /// <summary>Appending an integer writes its invariant decimal text and indents only when it starts the line.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task AppendIntWritesInvariantDecimal() =>
        Gen.Select(Gen.Int[0, MaxLevel], Gen.Int[0, int.MaxValue]).SampleAsync(static async (level, value) =>
        {
            var writer = SourceWriter.Rent(Capacity);
            for (var i = 0; i < level; i++)
            {
                _ = writer.Indent();
            }

            _ = writer.Append(value).Append(value).EndLine();

            var text = value.ToString(CultureInfo.InvariantCulture);
            await Assert.That(writer.ToString()).IsEqualTo($"{new string(' ', level * SourceWriter.IndentWidth)}{text}{text}\n");
        });

    /// <summary>A balanced block, however deep, leaves the writer at the level it started and closes every brace it opened.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task NestedBlocksBalance() =>
        Gen.Int[0, MaxLevel].SampleAsync(static async depth =>
        {
            var writer = SourceWriter.Rent(Capacity);
            for (var i = 0; i < depth; i++)
            {
                _ = writer.OpenBlock();
            }

            await Assert.That(writer.Level).IsEqualTo(depth);

            for (var i = 0; i < depth; i++)
            {
                _ = writer.CloseBlock();
            }

            var text = writer.ToString();
            await Assert.That(writer.Level).IsEqualTo(0);
            await Assert.That(CountOf(text, '{')).IsEqualTo(depth);
            await Assert.That(CountOf(text, '}')).IsEqualTo(depth);
            await Assert.That(text.EndsWith("}\n", StringComparison.Ordinal) || depth == 0).IsTrue();
        });

    /// <summary>A returned builder is reused clean: the next writer holds only what it wrote itself.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RentedWriterStartsEmptyAfterReturn() =>
        Gen.Select(LineText, LineText).SampleAsync(static async (first, second) =>
        {
            var firstText = SourceWriter.Rent(Capacity).Append(first).EndLine().ToStringAndReturn();
            var secondWriter = SourceWriter.Rent(Capacity);

            await Assert.That(secondWriter.ToString()).IsEqualTo(string.Empty);
            await Assert.That(secondWriter.Level).IsEqualTo(0);

            var secondText = secondWriter.Append(second).EndLine().ToStringAndReturn();

            await Assert.That(firstText).IsEqualTo($"{first}\n");
            await Assert.That(secondText).IsEqualTo($"{second}\n");
        });

    /// <summary>Counts the occurrences of a character.</summary>
    /// <param name="text">The text to scan.</param>
    /// <param name="value">The character to count.</param>
    /// <returns>The number of occurrences.</returns>
    private static int CountOf(string text, char value)
    {
        var count = 0;
        foreach (var c in text)
        {
            if (c == value)
            {
                count++;
            }
        }

        return count;
    }
}
