using LocalRag.Core.Search;

namespace LocalRag.Core.Answering;

/// <summary>One step of a streamed answer. They always come in this order: one Sources, many Token, one Done.</summary>
public abstract record AnswerEvent;

/// <summary>The hits given to the model. Sent first, so a page can show the sources and their ranks at once.</summary>
public sealed record SourcesEvent(IReadOnlyList<HybridHit> Sources) : AnswerEvent;

/// <summary>A piece of the answer, as the model writes it.</summary>
public sealed record TokenEvent(string Text) : AnswerEvent;

/// <summary>The whole answer (trimmed) and its citation check. Sent last.</summary>
public sealed record DoneEvent(Answer Answer) : AnswerEvent;
