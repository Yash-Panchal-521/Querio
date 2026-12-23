using System.Globalization;
using System.Text;

namespace Querio.Application.Questions;

/// <summary>
/// Turns the model's raw fragments into text and verified citations.
///
/// Fragments break anywhere, including inside "[12]", so a bracket is held back until it is clear
/// what it is. A number that matches no passage is dropped rather than shown: a citation leading
/// nowhere is worse than none, because it looks like evidence.
/// </summary>
internal sealed class AnswerReader(int sourceCount)
{
    /// <summary>Longest thing that could still be a citation, such as "[1, 2, 3, 4]".</summary>
    private const int LongestMarker = 24;

    private readonly StringBuilder opening = new();
    private readonly StringBuilder marker = new();
    private readonly StringBuilder signal = new();
    private readonly StringBuilder answer = new();
    private readonly SortedSet<int> cited = [];

    private bool started;

    /// <summary>The agreed signal turned up at the end of a real answer. Nothing after it counts.</summary>
    private bool ended;

    private char previous = ' ';

    /// <summary>
    /// A space seen but not yet shown, because dropping the marker after it drops the space too.
    /// </summary>
    private bool spaceHeld;

    /// <summary>The model said the passages do not hold the answer.</summary>
    public bool FoundNothing { get; private set; }

    /// <summary>What has been shown so far, with every surviving marker written as "[n]".</summary>
    public string Answer => answer.ToString().Trim();

    public IReadOnlySet<int> Cited => cited;

    public IReadOnlyList<AnswerEvent> Read(string fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);

        if (FoundNothing || ended)
        {
            return [];
        }

        if (started)
        {
            return Parse(fragment);
        }

        // Held until it is clear whether this is the agreed "no answer", so that word never
        // appears on screen and then vanishes.
        opening.Append(fragment);

        var soFar = opening.ToString().TrimStart();

        // Small models dress it up as a list item or a quotation.
        var bare = soFar.TrimStart(' ', '\n', '\r', '-', '*', '"', '\'', '`');

        if (bare.StartsWith(AnswerPrompts.NoAnswer, StringComparison.Ordinal))
        {
            FoundNothing = true;

            return [];
        }

        if (AnswerPrompts.NoAnswer.StartsWith(bare, StringComparison.Ordinal))
        {
            return [];
        }

        started = true;

        return Parse(soFar);
    }

    /// <summary>Lets go of anything still held. Call once, when the model has finished.</summary>
    public IReadOnlyList<AnswerEvent> Complete()
    {
        if (FoundNothing)
        {
            return [];
        }

        var events = new List<AnswerEvent>();

        if (!started)
        {
            started = true;
            events.AddRange(Parse(opening.ToString().TrimStart()));
        }

        // At most one of these holds anything, and none do once the answer has ended.
        Show($"{Released()}{marker}{signal}", events);
        marker.Clear();
        signal.Clear();

        return events;
    }

    private List<AnswerEvent> Parse(string fragment)
    {
        var events = new List<AnswerEvent>();
        var text = new StringBuilder(Released());

        foreach (var character in fragment)
        {
            if (marker.Length > 0)
            {
                if (character == ']')
                {
                    CloseMarker(text, events);

                    continue;
                }

                if ((char.IsAsciiDigit(character) || character is ',' or ' ') && marker.Length < LongestMarker)
                {
                    marker.Append(character);

                    continue;
                }

                // Ordinary brackets after all.
                text.Append(marker);
                marker.Clear();
            }

            if (HeldAsSignal(character, text))
            {
                if (ended)
                {
                    break;
                }

                continue;
            }

            (character == '[' ? marker : text).Append(character);
        }

        if (text.Length > 0 && text[^1] == ' ')
        {
            text.Length--;
            spaceHeld = true;
        }

        Show(text.ToString(), events);

        return events;
    }

    /// <summary>
    /// Small models answer properly and then add the signal for "no answer" as well. Held a letter
    /// at a time, like a marker, so it never reaches the screen.
    /// </summary>
    private bool HeldAsSignal(char character, StringBuilder text)
    {
        var before = previous;
        previous = character;

        if (signal.Length > 0 && character != AnswerPrompts.NoAnswer[signal.Length])
        {
            text.Append(signal);
            signal.Clear();
        }

        if (character != AnswerPrompts.NoAnswer[signal.Length] || (signal.Length == 0 && char.IsLetterOrDigit(before)))
        {
            return false;
        }

        signal.Append(character);

        if (signal.Length == AnswerPrompts.NoAnswer.Length)
        {
            signal.Clear();
            ended = true;
        }

        return true;
    }

    private void CloseMarker(StringBuilder text, List<AnswerEvent> events)
    {
        var numbers = marker.ToString(1, marker.Length - 1)
            .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);

        marker.Clear();

        if (numbers.Length == 0)
        {
            text.Append("[]");

            return;
        }

        var known = numbers
            .Select(number => int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0)
            .Where(number => number >= 1 && number <= sourceCount)
            .Distinct()
            .ToArray();

        if (known.Length == 0)
        {
            // Takes the space before it as well, so "26 weeks [9]." does not become "26 weeks ."
            if (text.Length > 0 && text[^1] == ' ')
            {
                text.Length--;
            }

            return;
        }

        Show(text.ToString(), events);
        text.Clear();

        foreach (var number in known)
        {
            cited.Add(number);
            answer.Append(CultureInfo.InvariantCulture, $"[{number}]");
            events.Add(new AnswerCitation(number));
        }
    }

    private string Released()
    {
        var space = spaceHeld ? " " : string.Empty;
        spaceHeld = false;

        return space;
    }

    private void Show(string text, List<AnswerEvent> events)
    {
        if (text.Length == 0)
        {
            return;
        }

        answer.Append(text);
        events.Add(new AnswerText(text));
    }
}
