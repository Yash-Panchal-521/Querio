using Querio.Application.Questions;

namespace Querio.Application.Tests.Questions;

/// <summary>
/// The promise is that a citation can be followed. Everything here is a way that promise could
/// break without anything throwing.
/// </summary>
public sealed class AnswerReaderTests
{
    [Fact]
    public void Text_and_citations_come_out_separately()
    {
        var events = ReadAll(3, "Parental leave is 26 weeks [2]. Dental is included [1].");

        events.ShouldBe(
        [
            new AnswerText("Parental leave is 26 weeks "),
            new AnswerCitation(2),
            new AnswerText(". Dental is included "),
            new AnswerCitation(1),
            new AnswerText("."),
        ]);
    }

    [Fact]
    public void A_marker_split_across_fragments_is_still_one_citation()
    {
        var events = ReadAll(12, "Yes ", "[", "1", "2", "]", ".");

        events.OfType<AnswerCitation>().ShouldBe([new AnswerCitation(12)]);
        Text(events).ShouldBe("Yes .");
    }

    [Fact]
    public void However_the_model_splits_an_answer_the_result_is_the_same()
    {
        const string Whole = "A [1]. B [2, 3], list[0] and [note] then [9]. NO, NO_ONE. End [";

        var expected = Rendered(ReadAll(3, Whole));

        for (var size = 1; size < Whole.Length; size++)
        {
            var pieces = Whole.Chunk(size).Select(piece => new string(piece)).ToArray();

            Rendered(ReadAll(3, pieces)).ShouldBe(expected, $"split every {size} characters");
        }
    }

    [Theory]
    [InlineData("It is 26 weeks [9].")]
    [InlineData("It is 26 weeks [0].")]
    [InlineData("It is 26 weeks [99999999999].")]
    public void A_number_that_matches_no_passage_is_never_shown(string answer)
    {
        var reader = new AnswerReader(3);
        var events = Read(reader, answer);

        events.OfType<AnswerCitation>().ShouldBeEmpty();
        Text(events).ShouldBe("It is 26 weeks.");
        reader.Cited.ShouldBeEmpty();
    }

    [Fact]
    public void Several_numbers_in_one_marker_are_several_citations()
    {
        var events = ReadAll(3, "Both agree [1, 3].");

        events.OfType<AnswerCitation>().Select(citation => citation.Number).ShouldBe([1, 3]);
    }

    [Fact]
    public void Ordinary_brackets_are_left_alone()
    {
        Text(ReadAll(3, "See [appendix A] and items[] and [")).ShouldBe("See [appendix A] and items[] and [");
    }

    [Theory]
    [InlineData("NO_ANSWER")]
    [InlineData("  NO_ANSWER.")]
    [InlineData("- NO_ANSWER")]
    [InlineData("\"", "NO_ANSWER\"")]
    [InlineData("-", " **NO", "_ANSWER**")]
    [InlineData("NO", "_ANS", "WER", " because the passages do not say")]
    public void Finding_nothing_is_recognised_and_never_reaches_the_screen(params string[] fragments)
    {
        var reader = new AnswerReader(3);

        Read(reader, fragments).ShouldBeEmpty();
        reader.FoundNothing.ShouldBeTrue();
    }

    [Fact]
    public void An_answer_that_merely_starts_like_the_signal_is_still_an_answer()
    {
        var reader = new AnswerReader(1);

        Text(Read(reader, "NO", ", it is not covered [1].")).ShouldBe("NO, it is not covered .");
        reader.FoundNothing.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Call 4400 [1]. NO_ANSWER")]
    [InlineData("Call 4400 [1]", ". NO", "_AN", "SWER", " and more")]
    [InlineData("Call 4400 [1].\nNO_ANSWER.")]
    public void A_real_answer_with_the_signal_tacked_on_is_still_an_answer(params string[] fragments)
    {
        var reader = new AnswerReader(1);

        Text(Read(reader, fragments)).TrimEnd().ShouldBe("Call 4400 .");
        reader.Answer.ShouldBe("Call 4400 [1].");
        reader.FoundNothing.ShouldBeFalse();
    }

    [Fact]
    public void A_list_is_not_mistaken_for_it()
    {
        Text(ReadAll(1, "-", " Nothing is said about pay.\n- Or pensions.")).ShouldBe("- Nothing is said about pay.\n- Or pensions.");
    }

    [Fact]
    public void A_very_short_answer_is_not_held_back_forever()
    {
        Text(ReadAll(1, "N")).ShouldBe("N");
    }

    [Fact]
    public void The_stored_answer_keeps_only_the_citations_that_survived()
    {
        var reader = new AnswerReader(2);
        Read(reader, "One [1]. Two [7]. Both [1,2].");

        reader.Answer.ShouldBe("One [1]. Two. Both [1][2].");
        reader.Cited.ShouldBe([1, 2]);
    }

    private static List<AnswerEvent> ReadAll(int sources, params string[] fragments) =>
        Read(new AnswerReader(sources), fragments);

    private static List<AnswerEvent> Read(AnswerReader reader, params string[] fragments) =>
        [.. fragments.SelectMany(reader.Read), .. reader.Complete()];

    private static string Text(IEnumerable<AnswerEvent> events) =>
        string.Concat(events.OfType<AnswerText>().Select(text => text.Text));

    private static string Rendered(IEnumerable<AnswerEvent> events) =>
        string.Concat(events.Select(happened => happened switch
        {
            AnswerText text => text.Text,
            AnswerCitation citation => $"⟦{citation.Number}⟧",
            _ => string.Empty,
        }));
}
