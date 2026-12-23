using Querio.Application.Questions;

namespace Querio.Application.Tests.Questions;

public sealed class ReciprocalRankFusionTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void Two_good_places_beat_one_first_place() =>
        ReciprocalRankFusion.Fuse([A, B], [C, B])[0].ShouldBe(B);

    [Fact]
    public void One_empty_list_leaves_the_other_in_its_own_order() =>
        ReciprocalRankFusion.Fuse([], [C, A, B]).ShouldBe([C, A, B]);

    [Fact]
    public void Ties_are_settled_the_same_way_every_time()
    {
        ReciprocalRankFusion.Fuse([B], [A]).ShouldBe([A, B]);
        ReciprocalRankFusion.Fuse([A], [B]).ShouldBe([A, B]);
    }

    [Fact]
    public void Nothing_in_means_nothing_out() => ReciprocalRankFusion.Fuse([], []).ShouldBeEmpty();
}
