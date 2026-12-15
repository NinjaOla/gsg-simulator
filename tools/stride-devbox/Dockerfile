FROM mcr.microsoft.com/dotnet/runtime:10.0-noble

RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
    xvfb xauth openbox xdotool imagemagick x11-utils jq mesa-vulkan-drivers vulkan-tools \
    libgl1-mesa-dri libgl1 libopenal1 libsdl2-2.0-0 fonts-dejavu-core \
    fonts-liberation fontconfig libfreeimage3 \
    && apt-get clean

RUN ln -s /usr/lib/x86_64-linux-gnu/libfreeimage.so.3 /usr/local/lib/libfreeimage.so \
    && ln -s /usr/lib/x86_64-linux-gnu/libfreetype.so.6 /usr/local/lib/libfreetype.so

ENV HOME=/tmp SDL_VIDEODRIVER=x11 ALSOFT_DRIVERS=null
WORKDIR /output
ENTRYPOINT ["xvfb-run", "-s", "-screen 0 1600x900x24 -nolisten tcp", "bash", "/devbox/run.sh"]
