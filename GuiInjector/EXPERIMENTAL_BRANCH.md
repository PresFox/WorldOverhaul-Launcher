# Stable and Beta runtime distribution

The launcher reads a single schema 5 `version.json` for both release channels. Stable is the default. On upgrade, an installation with the retired Experimental selection moves to Beta. Both channels use the same launcher and the same component format. The backend contract describes which packages can be installed. [Feed contract](../website/README.md)

A component release manifest supplies the binaries and resources for its Workshop item. After the updates, file checks and subscription changes finish, the launcher scans the DLLs directly in `WorldOverhaul/bin` and writes the Loader registry at `WorldOverhaul/wo_packages.ini`. It reads each component's exported descriptor from disk. Ordinary dependency DLLs stay outside the registry.

New components start enabled with zero delay. Later scans preserve each installed component's enabled flag, delay and load order, along with the Loader settings. Removing a DLL drops its registration. An existing registration in `bin-exp/` remains usable while its DLL is there. If the component moves into `bin/`, its settings move with it. Core must be present and enabled for Play.

Third-party DLL imports require the player's DLL-support setting. Add DLL copies the selected file into `bin` and enables it for the next launch. Debug Play uses the installed Loader and registered DLLs, with matching PDBs beside the binaries. A development installation can use its local builds while player packages are awaiting Workshop publication.
