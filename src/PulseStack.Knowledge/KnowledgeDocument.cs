namespace PulseStack.Knowledge;

/// <summary>A piece of reference material to ingest.</summary>
/// <param name="Id">A stable identity, for example the file path. Ingesting the same id again replaces its chunks.</param>
/// <param name="Name">A readable name shown in citations, for example the file name.</param>
/// <param name="Text">The content. Markdown headings are used to label chunks.</param>
public sealed record KnowledgeDocument(string Id, string Name, string Text);
