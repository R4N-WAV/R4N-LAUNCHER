# mirror/inbox

One-time path for publishing a public distribution copy of a release whose source repository is private
(Isai, Neethi): put `r4n-manifest.json`, every file it names and `source.json` (`{"repo": "...", "tag": "..."}`)
in `mirror/inbox/<productId>/<version>/` and push; the catalog workflow publishes release
`<productId>-v<version>` here (identical bytes, verified) and the files can then be deleted again.

Automatic alternative (nothing to commit): add a repository secret `R4N_SOURCE_TOKEN` with read access to the
private product repositories; the catalog workflow then copies every new release by itself.
