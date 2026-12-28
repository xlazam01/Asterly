# Rig and Site data lives in `astro-data/`, outside the Asterly repo's history

For v1 the Rig, Site, Horizon and Project files live in an `astro-data/` folder inside the Asterly folder. The folder is not committed to the Asterly repo. Once the basic app skeleton exists it moves into its own private data repo, which holds metadata only. The app and CLI take the data path as a setting, so the move changes no code.

Committing the files into Asterly would put personal Site coordinates and horizons into a repo that is meant to become shareable later. A separate repo from day one was rejected as overhead while the file formats are still changing.
