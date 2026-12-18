# A clip overwrites what it lands on

Live does not let two arrangement clips on a track overlap, and how it would read a set that has them
is unknown. When an edit adds, duplicates, moves or lengthens a clip over others on its track, AbleKit
does what Live's arrangement does: the part underneath is trimmed, split or removed, at the time of
the call. The method returns the clips it changed, so the loss is never silent.

## Considered Options

- **Refuse the edit**, leaving the caller to make room first. Nothing is lost by accident, but the
  caller has to work out trims and splits that Live does for its own users.
- **Check only when saving**. Clips could pass through each other along the way, but the error would
  come far from the call that caused it.
- **Overwrite** (chosen). It is what a user of Live expects.

## Consequences

Moving several clips one at a time can make one overwrite the next before its turn comes. Moving them
together is a single operation, in which the moved clips do not overwrite each other on the way.
