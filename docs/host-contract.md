# Lidarr-Hostvertrag

Getestete Referenz: `ghcr.io/hotio/lidarr:pr-plugins-e964d88`, Linux amd64, Manifest `sha256:b6ed0416a31adf5d6315dea4cf63066a0a9040cdded554c33c062edbad773573`. Die extrahierte `app/bin/Lidarr.Core.dll` meldet 3.1.2.4913. Beide Fetch-Überladungen und `InteractiveSearch` wurden per Reflection geprüft.

Im [plugins-Quellstand](https://github.com/Lidarr/Lidarr/tree/e42a7ca4fd633e021d69da7daa0368b870b0282e/src) kommt `ReleaseResource.DownloadAllowed` aus `RemoteAlbum`. `ReleaseInfo` bietet dem Indexer keine entsprechende verbindliche Sperre. `Lidarr.Api.V1/Indexers/ReleaseController.cs:130` ruft nach der Albumzuordnung `DownloadReport` auf. Eine zuverlässige Vorschau ist damit nicht belegt. Keine Treffer an Lidarr veröffentlichen. Diagnose nur im Testprojekt.
