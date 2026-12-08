# Stable and Beta runtime distribution

The launcher reads a single schema 5 `version.json` for both release channels. Stable is the default. On upgrade, an installation with the retired Experimental selection moves to Beta. Both channels use the same launcher and the same component format. The backend contract describes which packages can be installed. [Feed contract](../website/README.md)

A component release manifest supplies the files for its Workshop item. One manifest supplies `wo_packages.ini`. The launcher reconciles official component paths against its previous installation receipt, preserving third-party registrations and local enabled, delay and load-order choices. Core stays enabled. A DLL in `bin/` or `bin-exp/` is resolved at its exact registered path.

Third-party DLL imports require the player's DLL-support setting. Imports start disabled. Debug Play uses the installed Loader and registered DLLs, with matching PDBs beside the binaries. A development installation can use its local builds while player packages are awaiting Workshop publication.
