# Phase 2 desktop acceptance

Close all SHES instances and back up the entire SHES folder in Windows Documents before starting the new build. Startup migrates shes.db automatically. To restore, close SHES and restore the whole backup with the previous build. Use a disposable project for these checks.

1. Start the x64 app offline with a locally available ETS export. Check that existing projects still open and retain their structure. Close the project.
2. Try an incorrect password, then import with the correct password. Verify that navigation is locked during import, the progress ring completes, and errors or warnings are readable. A failed import must leave no partial project.
3. Double-click the imported project. Verify that Structure opens. Resize the window and compare several rooms and devices with ETS.
4. Open KNX analysis. Filter by device and group address individually when comparing counts. Follow a link from an address to an object and its device. Check the DPT and sending address against ETS.
5. In Functions, rename a suggestion, assign a room and save a draft. Try confirming an ambiguous command without a unique target. Expect validation. Choose one target per command role and confirm. Reject a different suggestion.
6. Create a manual function with an address, object, DPT, actuator, channel where available and a distinctive output label. Close and restart SHES without reopening the archive. Check the saved decisions, room and output.
7. Select the existing project and update from the same archive. Check that no duplicate revision or device appears. For a legacy project without history, review the initial association first.
8. Use a second export of the same ETS project with a renamed or renumbered bound address and one new address. Cancel the preview once and verify unchanged data. Repeat and accept. Check the import history, preserved manual output and draft status of affected confirmed functions. Unrelated decisions should remain unchanged.
9. Try updating from an unrelated export. Expect a conflict and unchanged history. Confirm that deleting the disposable project requires explicit confirmation and leaves other projects intact.

Record the build, ETS schema version and failing step when reporting an issue. Keep customer exports and credentials outside the repository.
