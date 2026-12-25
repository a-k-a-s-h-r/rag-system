using LocalRag.Core.Chunking;
using LocalRag.Core.Evaluation;

namespace LocalRag.Tests;

public class RankMetricsTests
{
    private static Chunk Make(string text) => new("a.md", "A", ["A"], 0, text);

    [Fact]
    public void RankOf_is_the_position_of_the_first_right_chunk_starting_at_1()
    {
        var ranked = new[] { Make("x"), Make("right one"), Make("right two") };

        Assert.Equal(2, RankMetrics.RankOf(ranked, c => c.Text.StartsWith("right")));
    }

    [Fact]
    public void RankOf_is_null_when_no_chunk_is_right_or_the_list_is_empty()
    {
        Assert.Null(RankMetrics.RankOf([Make("x"), Make("y")], c => c.Text == "z"));
        Assert.Null(RankMetrics.RankOf([], _ => true));
    }

    [Fact]
    public void HitRate_counts_ranks_inside_the_top_k()
    {
        int?[] ranks = [1, 3, null, 2];

        Assert.Equal(0.75, RankMetrics.HitRate(ranks, 5));
        Assert.Equal(0.5, RankMetrics.HitRate(ranks, 2));
        Assert.Equal(0.25, RankMetrics.HitRate(ranks, 1));
    }

    [Fact]
    public void HitRate_includes_rank_k_and_excludes_rank_k_plus_1()
    {
        Assert.Equal(1.0, RankMetrics.HitRate([5], 5));
        Assert.Equal(0.0, RankMetrics.HitRate([6], 5));
    }

    [Fact]
    public void Mrr_matches_the_worked_example()
    {
        // ranks 1, 3, not found, 2  ->  (1 + 1/3 + 0 + 1/2) / 4
        int?[] ranks = [1, 3, null, 2];

        Assert.Equal((1 + 1.0 / 3 + 0 + 0.5) / 4, RankMetrics.MeanReciprocalRank(ranks, 20), 10);
        Assert.Equal(0.4583, RankMetrics.MeanReciprocalRank(ranks, 20), 4);
    }

    [Fact]
    public void Mrr_is_1_when_every_right_chunk_is_first_and_0_when_none_is_found()
    {
        Assert.Equal(1.0, RankMetrics.MeanReciprocalRank([1, 1, 1], 20));
        Assert.Equal(0.0, RankMetrics.MeanReciprocalRank([null, null], 20));
    }

    [Fact]
    public void Mrr_counts_a_rank_beyond_the_cutoff_as_not_found()
    {
        Assert.Equal(0.0, RankMetrics.MeanReciprocalRank([7], 5));
        Assert.Equal(1.0 / 7, RankMetrics.MeanReciprocalRank([7], 20), 10);
    }

    [Fact]
    public void An_empty_list_of_ranks_is_an_error_not_NaN()
    {
        Assert.Throws<ArgumentException>(() => RankMetrics.HitRate([], 5));
        Assert.Throws<ArgumentException>(() => RankMetrics.MeanReciprocalRank([], 20));
    }

    [Fact]
    public void A_k_below_1_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RankMetrics.HitRate([1], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RankMetrics.MeanReciprocalRank([1], 0));
    }
}

public class EvidenceMatcherTests
{
    private static Chunk Make(string text) => new("a.md", "A", ["A"], 0, text);

    [Theory]
    [InlineData("You may work up to 30 days in one calendar year.", "UP TO")]
    [InlineData("You may work up to 30 days in one calendar year.", "30 days in one calendar year")]
    [InlineData("up to 30\ndays   in one\r\ncalendar year", "30 days in one calendar year")]
    [InlineData("| ERR-4291 | Rate limit exceeded |", "ERR-4291 | Rate limit exceeded")]
    public void Case_and_spacing_do_not_matter(string text, string evidence)
    {
        Assert.True(EvidenceMatcher.Matches(Make(text), evidence));
    }

    [Theory]
    [InlineData("You may work up to 30 days.", "40 days")]
    [InlineData("calendar year", "calendar-year")]
    public void Different_text_does_not_match(string text, string evidence)
    {
        Assert.False(EvidenceMatcher.Matches(Make(text), evidence));
    }

    [Fact]
    public void Only_the_chunk_text_counts_not_the_title_or_headings()
    {
        var chunk = new Chunk("a.md", "Expenses Guide", ["Expenses Guide", "Hotels"], 0, "Some body text.");

        Assert.False(EvidenceMatcher.Matches(chunk, "Hotels"));
        Assert.False(EvidenceMatcher.Matches(chunk, "Expenses Guide"));
    }
}

public class AnswerChecksTests
{
    [Fact]
    public void All_parts_must_be_in_the_answer_ignoring_case()
    {
        Assert.True(AnswerChecks.ContainsAll("It is 400 Euros.", ["400", "euros"]));
        Assert.False(AnswerChecks.ContainsAll("It is 400.", ["400", "euros"]));
    }

    [Fact]
    public void No_parts_means_nothing_to_check()
    {
        Assert.True(AnswerChecks.ContainsAll("anything", []));
        Assert.True(AnswerChecks.ContainsAll("anything", null));
    }
}

public class QuestionFileTests
{
    private static readonly Chunk[] Chunks =
    [
        new("a.md", "A", ["A"], 0, "You may work up to 30 days in one calendar year."),
        new("b.md", "B", ["B"], 0, "The hotel limit is 150 euros per night."),
    ];

    private static EvalQuestion Good(string id = "q1") => new(id, QuestionTypes.Exact, "How many days?", "up to 30 days");

    [Fact]
    public void A_good_set_has_no_problems()
    {
        var questions = new[] { Good("q1"), new EvalQuestion("q2", QuestionTypes.Unanswerable, "Pizza?") };

        Assert.Empty(QuestionFile.Validate(questions, Chunks));
    }

    [Fact]
    public void Evidence_that_is_in_no_chunk_is_reported_with_the_text()
    {
        var problems = QuestionFile.Validate([new("q1", QuestionTypes.Exact, "?", "a text nobody wrote")], Chunks);

        var problem = Assert.Single(problems);
        Assert.Contains("q1", problem);
        Assert.Contains("a text nobody wrote", problem);
    }

    [Fact]
    public void Duplicate_ids_are_reported()
    {
        var problems = QuestionFile.Validate([Good("q1"), Good("q1")], Chunks);

        Assert.Contains(problems, p => p.Contains("'q1'") && p.Contains("2 times"));
    }

    [Fact]
    public void An_unknown_type_is_reported()
    {
        var problems = QuestionFile.Validate([new("q1", "easy", "?", "up to 30 days")], Chunks);

        Assert.Contains(problems, p => p.Contains("'easy'"));
    }

    [Fact]
    public void An_answerable_question_without_evidence_is_reported()
    {
        var problems = QuestionFile.Validate([Good("q1"), new("q2", QuestionTypes.Paraphrase, "?", null)], Chunks);

        Assert.Contains(problems, p => p.StartsWith("q2") && p.Contains("needs an evidence"));
    }

    [Fact]
    public void An_unanswerable_question_with_evidence_is_reported()
    {
        var problems = QuestionFile.Validate([Good("q1"), new("q2", QuestionTypes.Unanswerable, "?", "up to 30 days")], Chunks);

        Assert.Contains(problems, p => p.StartsWith("q2") && p.Contains("must not have"));
    }

    [Fact]
    public void Empty_text_and_missing_id_are_reported()
    {
        var problems = QuestionFile.Validate([Good("q1"), new("", QuestionTypes.Unanswerable, " ")], Chunks);

        Assert.Contains(problems, p => p.Contains("no id"));
        Assert.Contains(problems, p => p.Contains("question text is empty"));
    }

    [Fact]
    public void An_empty_list_and_a_list_with_only_unanswerable_questions_are_reported()
    {
        Assert.Contains(QuestionFile.Validate([], Chunks), p => p.Contains("no questions"));
        Assert.Contains(
            QuestionFile.Validate([new("q1", QuestionTypes.Unanswerable, "Pizza?")], Chunks),
            p => p.Contains("no answerable question"));
    }

    [Fact]
    public void Parse_reads_the_json_names_in_camel_case()
    {
        var questions = QuestionFile.Parse("""
            { "questions": [
              { "id": "q1", "type": "exact", "question": "How many?", "evidence": "30 days", "answerContains": ["30"] },
              { "id": "q2", "type": "unanswerable", "question": "Pizza?" }
            ] }
            """);

        Assert.Equal(2, questions.Count);
        Assert.Equal("30 days", questions[0].Evidence);
        Assert.Equal(["30"], questions[0].AnswerContains);
        Assert.True(questions[0].Answerable);
        Assert.False(questions[1].Answerable);
        Assert.Null(questions[1].Evidence);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"questions\": [ { \"id\": \"q1\" ")]
    [InlineData("{}")]
    [InlineData("null")]
    public void A_broken_file_gives_a_clear_error(string json)
    {
        Assert.Throws<InvalidDataException>(() => QuestionFile.Parse(json));
    }

    [Fact]
    public void A_missing_file_gives_a_clear_error()
    {
        Assert.Throws<FileNotFoundException>(() => QuestionFile.Load("/this/does/not/exist.json"));
    }
}
