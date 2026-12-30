# Phase 2 desktop acceptance

Close all SHES instances and back up the entire SHES folder in Windows Documents before starting the new build. Startup migrates shes.db automatically. To restore, close SHES and restore the whole backup with the previous build. Use a disposable project for these checks.

1. Start the x64 app offline with a locally available ETS export. Check that existing projects still open and retain their structure. Close the project.
2. Try an incorrect password, then import with the correct password. Verify that navigation is locked during import, the progress ring completes, and errors or warnings are readable. A failed import must leave no partial project.
3. Left-click the imported project tile once. Verify that Structure opens immediately. Resize the window and compare several rooms and devices with ETS.
   - Return to Projects and double-click the tile. Verify that Structure opens only once.
   - Return to Projects and try Edit, disabled Export and the More menu. Verify that the project stays closed unless you explicitly select Open.
4. Update from the same archive. Check that no duplicate revision or device appears. For a project without a source mapping, verify that the preview blocks the update and the project remains editable.
5. Rename a group address and add another in ETS. Cancel the update preview and verify unchanged data. Repeat and accept. Check the import history.
6. Try updating from an unrelated export. Expect a conflict and unchanged history. Confirm that deleting the disposable project requires explicit confirmation and leaves other projects intact.

Record the build, ETS schema version and failing step when reporting an issue. Keep customer exports and credentials outside the repository.
