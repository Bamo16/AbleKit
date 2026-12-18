# Edit a set's text, never write a set out from a model

`LiveSet` models part of a Live set, and Live keeps far more in the file than any model here will
cover. So `LiveSetEditor` changes a set by replacing, inserting or removing only the XML an edit
targets, and every other character stays as Live wrote it. A set is never saved by serializing
`LiveSet`, because whatever the model leaves out (devices, plug-in state, settings a later Live adds)
would be lost without a warning.

## Considered Options

- **Model the whole format and serialize it**, as most file libraries do. It gives a simpler API, where
  you change properties and save, but it is only safe while the model is complete, and the format is
  undocumented and changes with Live.
- **Edit the text** (chosen). Each kind of edit has to be written on its own, and there is no setting a
  property on `LiveSet` and saving it.

## Consequences

- New clips, tracks and sets are inserted as XML that Live wrote: a template in the library, or a
  device preset from the user's Live. A template belongs to the Live file version it came from.
- What the editor does not understand, such as a device, it can still carry whole when a track is
  duplicated or a preset is inserted.
