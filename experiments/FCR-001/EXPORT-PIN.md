# WI-0020: static Layout exporter dependency correction
2026-12-21, execution EXE-20261221T134900917Z-effd1e79.
Baseline Studio 8cf78deaee806fde4a832145cda7a58d4b728c95. Forma pilot WI-0079
found export of a project identifying Forma 1.0.1 names the older workflow
capability stylesheet pin 0.4.0. Verified vendor source 0ddbfc968aeb79062513da97d06d1ea959dcf02a
(59 files) and Echelon theme 1.1.0 (11 files). Static Layout export now gets
its fallback dependency release from the embedded existing capability lock.
No new catalog. Verified icon release override unchanged. Direct portable
workflow export remains identical to Forma's own renderer: separate scope.

Build initially found nullability errors, fixed by explicit missing-resource
and version handling. First engine test run 118/120: expected declaration
changes in characterization and direct workflow parity. Narrowed fix to
Layout page/component only and regenerated the six affected characterization
scenarios; reviewed golden changes (dependency declarations and derivative
hashes, unchanged project/body for documents). Final build succeeded,
0 warnings/errors; engine suite 120/120. CLI build succeeded. Standard
npm html:export command failed at its implicit dotnet run build with no
diagnostics; using the same script logic with the already built CLI DLL
instead passed regeneration and check (9 reference files match, only 2 fragment
dependency comments changed). No site source or production deployments changed.

The Forma strict adapter now accepts the exploratory partial hero at exact
pin 1.0.1; generated fragment SHA-256
f56508b88d059c60c591444f028e1b190fab6d5113d016fc1ea7268477e4d05c.
This is not full marketing parity. Forma pilot owns rendered evidence and
further marketing design vocabulary. Browser/WASM export build and CI remain
unverified here. No merge/release approval claimed.
