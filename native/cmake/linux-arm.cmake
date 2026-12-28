# Builds the Linux armhf libraries for the MiSTer's Cortex-A9 with Debian's cross compiler
# (Debian 12, glibc 2.36: the MiSTer loads them with that glibc, carried beside the app).
# eng/mister/Dockerfile provides it.
set(CMAKE_SYSTEM_NAME Linux)
set(CMAKE_SYSTEM_PROCESSOR arm)
set(WADDAMBURO_CROSS_PREFIX arm-linux-gnueabihf-)
set(CMAKE_C_COMPILER ${WADDAMBURO_CROSS_PREFIX}gcc)
set(CMAKE_CXX_COMPILER ${WADDAMBURO_CROSS_PREFIX}g++)
set(CMAKE_C_FLAGS_INIT "-mcpu=cortex-a9 -mfpu=neon -mfloat-abi=hard")
set(CMAKE_CXX_FLAGS_INIT "-mcpu=cortex-a9 -mfpu=neon -mfloat-abi=hard")
set(CMAKE_FIND_ROOT_PATH /usr/arm-linux-gnueabihf /usr/lib/arm-linux-gnueabihf)
set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY BOTH)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE BOTH)
set(CMAKE_LIBRARY_ARCHITECTURE arm-linux-gnueabihf)
