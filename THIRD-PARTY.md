# Third-party data, code and media

Everything in this repository that somebody else made. Agents and people update it
in the same commit that adds, changes or removes such a thing; the rules are in
[AGENTS.md](AGENTS.md#third-party-licences).

This is a working list, not legal advice. **"Check"** means nobody has read the
terms at the source yet. Clear those before the game is published or sold.

## Must be shown to players

Put these lines in the credits screen of anything we release that uses the data.

- Earth Real population: Bondarenko et al. (2025), [WorldPop R2025A v1](https://doi.org/10.5258/SOTON/WP00845), University of Southampton, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). 2025 estimates regrouped and rounded to kilometre cells. The separate derived population database is available under [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/).
- Population: © European Union, Eurostat, [Census Grid 2021 V3](https://ec.europa.eu/eurostat/web/gisco/geodata/population-distribution/population-grids), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Nordic totals assigned to provinces, fitted to mapped land and coloured; remaining cells moved to the nearest populated square. Eurostat is not responsible for these changes.
- Age estimates: Source: [Eurostat, Population on 1 January by age and sex (demo_pjan)](https://ec.europa.eu/eurostat/databrowser/view/demo_pjan/default/table?lang=en), accessed 29 December 2026. National 2021 shares scaled to game province populations. Eurostat is not responsible for these changes.
- Birth and death rates: Source: Eurostat [demo_gind](https://ec.europa.eu/eurostat/databrowser/view/demo_gind/default/table?lang=en) and [demo_mlifetable](https://ec.europa.eu/eurostat/databrowser/view/demo_mlifetable/default/table?lang=en), accessed 29 December 2026. National 2021 rates applied monthly, sharing the 95+ death rate across older ages. Eurostat is not responsible for these changes.
- Maritime boundaries: Flanders Marine Institute, marineregions.org, CC BY 4.0
- Sweden transport: [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright), [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). Norway border joins also use existing ©Kartverket N250 endpoints (CC BY 4.0).
- Plate boundaries: Peter Bird (2003), Hugo Ahlenius, Nordpil, ODC-By
- Weather data: NOAA Physical Sciences Laboratory, Boulder, Colorado, USA
- Norway map: [©Kartverket](https://www.kartverket.no/), N250 Kartdata, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Filtered, simplified and reprojected.
- Norway settlements: [Statistisk sentralbyrå (SSB)](https://www.ssb.no/), Tettsteder 2026 and table 04859, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Selected, classified and reduced to map points or a simplified urban footprint.
- Sandvika name and location: SSR [©Kartverket](https://www.kartverket.no/), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- Finland rivers, roads and railways: [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright), [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/), selected and simplified.
- Finnish urban populations and names: Source: [Statistics Finland](https://stat.fi/en/statistics/vaerak), Population structure, table 15k6, 31 December 2025. Aggregated, selected and classified under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- *If the `proto/frontline` data is used:* © OpenStreetMap contributors, ODbL 1.0
- *If the `proto/frontline` data is used:* GeoNames, geonames.org, CC BY 4.0

## Data

[Earth Demo](src/SimEngine.Game/data/packs/earth-demo/bodies/earth/) uses local
copies made 28 December 2026 from Norway 1.6.0 (Kartverket N250, SSB and SSR)
and Earth Old 2.0.0 (Natural Earth province IDs and the entire `climate/` tree,
not marine claims). County IDs and climate links were remapped, combining
areas for merged counties. The source, licence, credit and **Check** entries
below apply equally to these copies.

| What | Where in the repository | Source | Licence | We must |
| --- | --- | --- | --- | --- |
| National single-year age counts, Norway, Sweden and Finland | [Earth Demo profiles](src/SimEngine.Game/data/packs/earth-demo/bodies/earth/population/age-profiles.json), [importer](tools/NordicAgeProfiles.cs) | [Eurostat demo_pjan](https://ec.europa.eu/eurostat/api/dissemination/statistics/1.0/data/demo_pjan?lang=en&time=2021&sex=T&geo=NO&geo=SE&geo=FI), 1 January 2021, fetched 29 December 2026 | [Eurostat statistical data reuse](https://ec.europa.eu/eurostat/help/copyright-notice), EU/EFTA, commercial use permitted with attribution | Keep datacode, access date, changes and disclaimer above |
| Nordic crude birth and age-specific death rates | [Earth Demo profiles](src/SimEngine.Game/data/packs/earth-demo/bodies/earth/population/age-profiles.json), [importer](tools/NordicAgeProfiles.cs) | Eurostat [demo_gind, GBIRTHRT](https://ec.europa.eu/eurostat/databrowser/view/demo_gind/default/table?lang=en) and [demo_mlifetable, DEATHRATE](https://ec.europa.eu/eurostat/databrowser/view/demo_mlifetable/default/table?lang=en), 2021, fetched 29 December 2026 | [Eurostat statistical data reuse](https://ec.europa.eu/eurostat/help/copyright-notice), EU/EFTA, commercial use permitted with attribution | Keep datacodes, access date, changes and disclaimer above |
| Global population estimates, tiled and rounded | [Earth Real population database](src/SimEngine.Game/data/packs/earth-real/bodies/earth/population/worldpop-2025.state), [importer](tools/earth2_population.py) | [WorldPop 2025 constrained global mosaic, R2025A v1](https://hub.worldpop.org/geodata/summary?id=80031), fetched 29 December 2026 | [DOI record](https://api.datacite.org/dois/10.5258/SOTON/WP00845): CC BY 4.0. Apply WorldPop's ODbL condition conservatively because the [release statement](https://data.worldpop.org/repo/prj/Global_2015_2030/R2025A/doc/Global2_Release_Statement_R2025A_v1.pdf) describes Microsoft Building Footprints inputs. | Credit above, identify changes, keep separate and offer the derived database under ODbL 1.0, not the game code. |
| Nordic 1 km population totals and fitted distribution | [Source extract](tools/nordic-source/nordic.csv.gz), [Earth Demo population](src/SimEngine.Game/data/packs/earth-demo/bodies/earth/population/europe/nordic.csv.gz) | [Eurostat Census Grid 2021 V3](https://gisco-services.ec.europa.eu/census/2021/Eurostat_Census-GRID_2021_V3.zip), fetched 29 December 2026; fitted to Earth Demo's Kartverket N250 and Natural Earth geography below | [CC BY 4.0](https://ec.europa.eu/eurostat/web/gisco/geodata/population-distribution); [Kartverket CC BY 4.0](https://www.kartverket.no/en/api-and-data/terms-of-use), [Natural Earth public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Keep Eurostat and Norway credits, licence, changes and disclaimer above |
| Country and state borders, and the province IDs taken from its `adm1_code` | `src/SimEngine.Game/data/packs/earth-old/`, `tests/Fixtures/` | [Natural Earth](https://www.naturalearthdata.com/) | Public domain | Nothing |
| Global dry land and Oslo province | [Earth Real](src/SimEngine.Game/data/packs/earth-real/bodies/earth/) | [Natural Earth 1:10m physical vectors](https://www.naturalearthdata.com/downloads/10m-physical-vectors/) land 5.1.1 minus lakes 5.0.0, 28 December 2026; Oslo from Earth Old 2.0.0 admin-1 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Worldwide road and rail overlays | [Earth Real](src/SimEngine.Game/data/packs/earth-real/bodies/earth/) | [Natural Earth 1:10m cultural vectors](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/), roads 5.0.0 and railroads 4.1.0, 29 December 2026; Norway and Sweden extracts with admin-0 countries 5.1.1, 28 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Worldwide settlement markers, names and population estimates, adjusted to dry land | [Earth Real cities](src/SimEngine.Game/data/packs/earth-real/bodies/earth/cities/) | [Natural Earth 1:10m Populated Places 5.1.2](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/10m-populated-places/) and [admin-0 countries 5.1.1](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/), 29 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Built-up footprints matched to named places, simplified and clipped to dry land | [Earth Real cities](src/SimEngine.Game/data/packs/earth-real/bodies/earth/cities/) | [Natural Earth 1:10m Urban Areas](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/10m-urban-area/), archive 4.1.0, 29 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Worldwide airport and port markers, selected, classified and adjusted to dry land | [Earth Real airports](src/SimEngine.Game/data/packs/earth-real/bodies/earth/airports/) and [ports](src/SimEngine.Game/data/packs/earth-real/bodies/earth/ports/) | Natural Earth 1:10m [Airports 5.0.0](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/airports/), [Ports 5.0.0](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/ports/) and [admin-0 countries 5.1.1](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/), 29 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Swedish, Finnish and Åland land, administration, IDs and lake cutouts; weather links restored from Earth | [Earth Demo](src/SimEngine.Game/data/README.md#earth-demo) | [Natural Earth](https://www.naturalearthdata.com/about/terms-of-use/), Earth Old 2.0.0 admin-1 and [1:10m lakes 5.0.0](https://naturalearth.s3.amazonaws.com/10m_physical/ne_10m_lakes.zip), 28 December 2026 | Public domain; Norwegian seam and Østfold lake edges aligned to N250 (CC BY 4.0) | Retain Norway credit above |
| Finnish river traces | Earth Demo `rivers/europe/finland/` ([processing](tools/finland/README.md)) | [OSM via Geofabrik Finland](https://download.geofabrik.de/europe/finland/finland-261227.osm.pbf), 27 December 2026, fetched 28 December | [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) | Credit contributors, retain notice and offer these standalone derivative databases under ODbL, not game code |
| Finnish roads | Earth Demo `roads/europe/finland/network.geojson` | [OSM via Geofabrik Finland](https://download.geofabrik.de/europe/finland/finland-261227.osm.pbf), 27 December 2026, fetched 28 December | [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) | Credit contributors, retain notice and share this derivative database under ODbL. Separate original `alignment.geojson` joins the existing ©Kartverket N250 Norway endpoints (see Norway credit) |
| Finnish railway corridors | Earth Demo `railways/europe/finland/network.geojson` | [OSM via Geofabrik Finland](https://download.geofabrik.de/europe/finland/finland-261227.osm.pbf), 27 December 2026, fetched 28 December | [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) | Credit contributors, retain notice and share this derivative database under ODbL |
| Finnish urban locality codes, names and population | Earth Demo `cities/europe/finland/urban.geojson`, `tools/finland/anchors.txt` | [Statistics Finland 15k6](https://pxdata.stat.fi/PxWeb/api/v1/en/StatFin/vaerak/15k6.px), 31 December 2025, fetched 28 December 2026 | [CC BY 4.0](https://stat.fi/en/about-us/get-to-know-statistics-finland/legislation/terms-of-use) | Credit Statistics Finland, link licence and identify edits |
| Generalised Helsinki built-up area | Earth Demo `cities/europe/finland/urban.geojson` | [Natural Earth 1:10m urban areas](https://naturalearth.s3.amazonaws.com/10m_cultural/ne_10m_urban_areas.zip), fetched 28 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | No attribution required |
| Swedish river traces | Earth Demo `bodies/earth/rivers/europe/sweden/` | [Natural Earth 1:10m Rivers + Lake Centerlines 5.0.0](https://naturalearth.s3.amazonaws.com/10m_physical/ne_10m_rivers_lake_centerlines.zip), fetched 28 December 2026 | [Public domain](https://www.naturalearthdata.com/about/terms-of-use/) | Nothing |
| Swedish strategic roads and car ferries | Earth Demo `bodies/earth/roads/europe/sweden/` | [OpenStreetMap via Geofabrik Sweden](https://download.geofabrik.de/europe/sweden/sweden-261227.osm.pbf), 27 December 2026, fetched 28 December 2026 | [ODbL 1.0](https://www.openstreetmap.org/copyright) | Credit contributors and share derived databases under ODbL. Keep `osm.geojson` separate. Short `border-joins.geojson` adapters reference existing Norway N250 endpoints; retain Norway credit. |
| Swedish operational railway corridors | Earth Demo `bodies/earth/railways/europe/sweden/` | [OpenStreetMap via Geofabrik Sweden](https://download.geofabrik.de/europe/sweden/sweden-261227.osm.pbf), 27 December 2026, fetched 28 December 2026 | [ODbL 1.0](https://www.openstreetmap.org/copyright) | Same attribution, share-alike and border adapter conditions as Swedish roads |
| Swedish airport names and interior points, including road access to transport hubs | Earth Demo `bodies/earth/{airports,roads}/europe/sweden/osm.geojson` | [OpenStreetMap via Geofabrik Sweden](https://download.geofabrik.de/europe/sweden/sweden-261227.osm.pbf), 27 December 2026, fetched 28 December 2026 | [ODbL 1.0](https://www.openstreetmap.org/copyright) | Credit contributors and share derived databases under ODbL; hand-placed port markers remain separate |
| Swedish statistical locality populations, points, names, IDs and Stockholm footprint | Earth Demo `bodies/earth/cities/europe/sweden/` | Statistics Sweden [Tätorter 2025](https://www.scb.se/en/services/open-data-api/open-geodata/localities/), fetched 28 December 2026 | [CC0](https://www.scb.se/en/services/open-data-api/) | Nothing |
| Rinkeby name and location | Earth Demo `bodies/earth/cities/europe/sweden/localities.geojson` | [Wikidata Q2575195](https://www.wikidata.org/wiki/Q2575195), P625, fetched 28 December 2026 | [CC0](https://www.wikidata.org/wiki/Wikidata:Licensing) | Nothing |
| Norway land, glaciers, inland waters, derived river traces, roads, inferred bridges and tunnels, car ferries, joined railway lines (two tracks assumed for gameplay), airport names and points, coastline-adjusted port markers, county boundaries, names and numbers | [Norway pack](src/SimEngine.Game/data/packs/minimal-demo/bodies/earth/) ([processing notes](src/SimEngine.Game/data/README.md#norway-map-pilot)) | [Kartverket N250 Kartdata](https://kartkatalog.geonorge.no/no/metadata/442cae64-b447-478d-b384-545bc1d9ab48), fetched 28 December 2026 | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | Credit [©Kartverket](https://www.kartverket.no/en/api-and-data/terms-of-use), link the licence and note modifications |
| Settlement names, IDs, population, points and simplified Oslo footprint derived from urban boundaries | [Norway cities](src/SimEngine.Game/data/packs/minimal-demo/bodies/earth/cities/europe/norway/) | SSB [Tettsteder 2026](https://kart.ssb.no/api/ogc/v1/tettsted_ogc_api/collections/tettsted_2026) and [table 04859](https://www.ssb.no/statbank/table/04859/), 1 January 2026, fetched 28 December 2026 | [CC BY 4.0](https://www.ssb.no/diverse/lisens) | Credit Statistisk sentralbyrå or SSB, link the licence and note modifications |
| Sandvika (Bærum) name and city reference point | [strategic.geojson](src/SimEngine.Game/data/packs/minimal-demo/bodies/earth/cities/europe/norway/strategic.geojson) | [Kartverket SSR](https://ws.geonorge.no/stedsnavn/v1/navn?sok=Sandvika&kommunenummer=3201&utkoordsys=4258), fetched 28 December 2026 | [CC BY 4.0](https://www.kartverket.no/en/api-and-data/terms-of-use) | Credit SSR ©Kartverket, link the licence and note modifications |
| Sea zones (EEZ) | `.../packs/earth-old/bodies/earth/marine.geojson` | [Marine Regions](https://www.marineregions.org/disclaimer.php) | CC BY from version 11 (2019). **Check:** our version is not recorded | Credit. Not for legal or navigational use |
| Climate normals | `.../packs/earth-old/bodies/earth/climate/regional/normals.json`, `climateZones.json` (means of the normals), `.../climate/cells.json` | [NOAA PSL](https://psl.noaa.gov/), NCEP/NCAR Reanalysis 1 | **Check** | Credit, as they ask |
| Hurricane chances per month | `.../packs/earth-old/bodies/earth/climate/regional/layers.json` (counted from the tracks) | [NOAA NHC, HURDAT2 1851–2025](https://www.nhc.noaa.gov/data/#hurdat) | **Check** | |
| Land mask, heights | `.../packs/earth-old/bodies/earth/climate/simulated/terrain.bin.gz` | NOAA GLOBE, ETOPO, ETOPO1 | **Check.** Fetched through `global-land-mask`, matplotlib basemap and fatiando-data | |
| Plate edges | `.../climate/simulated/plates.csv` | Bird (2003), converted by Nordpil | ODC Attribution | Credit |
| Earthquakes | `.../climate/simulated/quake-zones.csv` | US Geological Survey | **Check** | |
| Volcanoes, eruptions | `.../climate/simulated/volcanoes.csv`, `quake-zones.csv` | Global Volcanism Program, Smithsonian Institution | **Check** | |

### Only on prototype branches

| What | Where | Source | Licence | We must |
| --- | --- | --- | --- | --- |
| Population, GDP, cities | `proto/territory` and later: `.../world_admin1/people.json` | Natural Earth | Public domain | Nothing |
| Roads, railways, rivers, places in Finnmark | `proto/frontline`: `tools/SimEngine.GameLab/data/finnmark.json` | [OpenStreetMap](https://www.openstreetmap.org/copyright), fetched 25 December 2026 | **ODbL 1.0** | Credit, and share this file and data made from it on the same terms. Does not cover our code |
| Borders and coast of Finnmark | `proto/frontline`: `.../data/finnmark_borders.geojson` | OpenStreetMap, fetched 25 December 2026, simplified | **ODbL 1.0** | As above |
| Town populations | `.../data/finnmark.json` | [GeoNames](https://download.geonames.org/export/dump/readme.txt) | CC BY 4.0 | Credit |
| Lakes and glaciers | `proto/frontline`: `.../data/finnmark_impassable.geojson` | Natural Earth | Public domain | Nothing |

Pictures in `docs/gameplay/img/` are drawn from this data; they carry the credit.

## Code packages

Licences as stated in each package. Versions are in `Directory.Packages.props`.

| Package | Licence | Shipped with the game |
| --- | --- | --- |
| Akka and Akka.Hosting, Remote, Cluster, Cluster.Hosting, Cluster.Sharding | Apache 2.0 | Yes |
| Microsoft.Extensions.Hosting, System.Security.Cryptography.Pkcs | MIT | Yes |
| NetTopologySuite, NetTopologySuite.IO.GeoJSON | BSD 3-Clause | Yes |
| Newtonsoft.Json (comes with the line above) | MIT | Yes |
| Stride, Stride.CommunityToolkit.Windows | MIT | Yes |
| Spectre.Console | MIT | Console version |
| OpenTelemetry packages | Apache 2.0 | Yes |
| ILGPU, ILGPU.Algorithms | University of Illinois/NCSA | Yes |
| **SixLabors.ImageSharp.Drawing** and ImageSharp | **Six Labors Split License. Needs a licence key; can cost money** | Only the optional PNG map |
| Aspire.Hosting packages | MIT | No, development |
| xunit.v3, xunit.runner.visualstudio | Apache 2.0 | No, tests |
| coverlet.collector, Microsoft.NET.Test.Sdk, Microsoft.Extensions.TimeProvider.Testing | MIT | No, tests |

Packages that these bring along are not all listed. **Check** before a release.

## Fonts, pictures, sound, models

None from others are recorded.
