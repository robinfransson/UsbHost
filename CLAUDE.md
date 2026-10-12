# Working in this repo

- Work directly in the current working tree (the main checkout). Do not create or switch to a separate git
  worktree for changes; edit the files where they are.
- The user often has uncommitted changes in the tree. Leave them alone: do not revert, stash or overwrite them,
  and only touch the files the task needs.
- Before editing, check `git status`. If the user has uncommitted work in a file the task needs to change (or
  that a merge would overwrite), ask them how to proceed instead of guessing: commit it first, stash it, or
  work around it.
