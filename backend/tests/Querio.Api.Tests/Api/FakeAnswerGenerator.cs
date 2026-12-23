using System.Runtime.CompilerServices;
using Querio.Application.Common.Abstractions;

namespace Querio.Api.Tests.Api;

/// <summary>
/// Says what a test tells it to say, in the pieces the test chooses. What a real model writes is
/// not ours to assert on; what we do with it is.
/// </summary>
public sealed class FakeAnswerGenerator : IAnswerGenerator
{
    public string ModelIdentity => "fake-answers";

    public IReadOnlyList<string> Fragments { get; set; } = ["Yes [1]."];

    /// <summary>Thrown once the fragments have been sent.</summary>
    public Exception? FailAtEnd { get; set; }

    /// <summary>When set, waits after the fragments until the caller goes away.</summary>
    public bool Hang { get; set; }

    /// <summary>Runs once the fragments have been sent, while the answer is still open.</summary>
    public Func<Task>? BeforeEnd { get; set; }

    public List<AnswerPrompt> Prompts { get; } = [];

    public void Reset()
    {
        Fragments = ["Yes [1]."];
        FailAtEnd = null;
        Hang = false;
        BeforeEnd = null;
        Prompts.Clear();
    }

    public async IAsyncEnumerable<string> StreamAsync(
        AnswerPrompt prompt,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        lock (Prompts)
        {
            Prompts.Add(prompt);
        }

        foreach (var fragment in Fragments)
        {
            await Task.Yield();

            yield return fragment;
        }

        if (BeforeEnd is not null)
        {
            await BeforeEnd();
        }

        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (FailAtEnd is not null)
        {
            throw FailAtEnd;
        }
    }
}
