#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
project=src/SimEngine.Game.Ui.Stride
container="gsg-stride-devbox-$(id -u)"
if docker container inspect "$container" >/dev/null 2>&1; then
    echo "Devbox already running. Use bash tools/stride-devbox/control.sh stop before rebuilding." >&2
    exit 1
fi
docker build -q -t gsg-stride-devbox - < tools/stride-devbox/Dockerfile
sdk=$(dirname "$(readlink -f "$(command -v dotnet)")")
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
dotnet restore "$project" -p:StridePlatform=Linux -p:StrideGraphicsApi=Vulkan
docker run --rm --user "$(id -u):$(id -g)" \
    -v "$PWD:$PWD" -w "$PWD" -v "$sdk:/sdk:ro" \
    -v "$packages:$packages:ro" -e NUGET_PACKAGES="$packages" \
    -e LD_LIBRARY_PATH=/usr/local/lib --entrypoint /sdk/dotnet gsg-stride-devbox \
    build "$project" --no-restore -c Debug -p:StridePlatform=Linux -p:StrideGraphicsApi=Vulkan \
    -p:IntermediateOutputPath=obj/devbox/ -p:OutputPath=bin/devbox/ \
    -p:StrideCompileAssetBuildPath="$PWD/$project/obj/devbox/assets"
mkdir -p artifacts/stride
# Stride looks for the runtime shader compiler relative to the working directory.
compiler=$(jq -er '.libraries | to_entries[] | select(.key | startswith("Stride.Shaders.Compiler/")) | .value.path' \
    "$project/obj/project.assets.json")
exec docker run --name "$container" --init --rm --network none --ulimit core=0 --user "$(id -u):$(id -g)" \
    --mount "type=bind,src=$packages/$compiler/contentFiles/any/any/linux-x64,dst=/tmp/linux-x64,readonly" \
    -v "$PWD/$project/bin/devbox:/game" -v "$PWD/data:/data:ro" \
    -v "$PWD/tools/stride-devbox:/devbox:ro" -v "$PWD/artifacts/stride:/output" \
    gsg-stride-devbox "$@"
