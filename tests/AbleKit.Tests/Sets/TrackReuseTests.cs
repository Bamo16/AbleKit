using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>A new track does not take an id that a routing may still mean another track by.</summary>
public sealed class TrackReuseTests
{
    [Fact]
    public void A_removed_tracks_id_is_not_given_to_a_new_track()
    {
        var editor = LiveSetEditor.Create();
        editor.AddTrack(TrackKind.Audio, 0);
        var removed = editor.AddTrack(TrackKind.Audio, 1);
        editor.RemoveTrack(removed);

        var added = editor.AddTrack(TrackKind.Audio, 1);
        editor.RemoveTrack(added);
        var copy = editor.DuplicateTrack(editor.Set.Tracks[0].Id, withClips: false);

        Assert.True(added > removed);
        Assert.True(copy > added);
    }

    [Fact]
    public void An_id_a_routing_names_is_not_given_to_a_new_track()
    {
        var editor = LiveSetEditor.Create();
        editor.AddTrack(TrackKind.Audio, 0);

        // As one of Live's own saves holds it: a routing from a track that is not in the set.
        var dangling = SetText.Edit(
            editor.ToXml().Replace("AudioIn/External/M0", "AudioIn/Track.7/PostFxOut")
        );

        Assert.Equal(8, dangling.AddTrack(TrackKind.Audio, 1));
    }
}
