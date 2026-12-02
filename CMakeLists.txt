cmake_minimum_required(VERSION 3.20)
project(KbmPad CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release)
endif()

# ViGEmClient SDK root. Expected layout:
#   deps/ViGEmClient/include/ViGEm/{Client.h,Common.h}
#   deps/ViGEmClient/lib/x64/ViGEmClient.lib
#   deps/ViGEmClient/x64/ViGEmClient.dll
set(VIGEM_DIR "${CMAKE_SOURCE_DIR}/deps/ViGEmClient" CACHE PATH "ViGEmClient SDK root")

find_path(VIGEM_INCLUDE_DIR ViGEm/Client.h PATHS "${VIGEM_DIR}/include" NO_DEFAULT_PATH)
find_library(VIGEM_LIBRARY ViGEmClient PATHS "${VIGEM_DIR}/lib/x64" NO_DEFAULT_PATH)

if(NOT VIGEM_INCLUDE_DIR OR NOT VIGEM_LIBRARY)
    message(FATAL_ERROR "ViGEmClient SDK not found. Drop it into ${VIGEM_DIR} (include/, lib/x64/, x64/).")
endif()

add_executable(KbmPad
    src/main.cpp
    src/config.cpp
    src/input.cpp
    src/mapping.cpp)

target_include_directories(KbmPad PRIVATE src "${VIGEM_INCLUDE_DIR}")
target_link_libraries(KbmPad PRIVATE "${VIGEM_LIBRARY}" setupapi)

if(MSVC)
    target_compile_options(KbmPad PRIVATE /W4 /permissive-)
endif()

if(WIN32)
    set_target_properties(KbmPad PROPERTIES WIN32_EXECUTABLE OFF)  # console app
endif()

# Ship the runtime DLL next to the exe when the SDK provides it.
if(EXISTS "${VIGEM_DIR}/x64/ViGEmClient.dll")
    add_custom_command(TARGET KbmPad POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
                "${VIGEM_DIR}/x64/ViGEmClient.dll"
                "$<TARGET_FILE_DIR:KbmPad>")
endif()

# Convenience: copy the default config next to the exe if present.
if(EXISTS "${CMAKE_SOURCE_DIR}/config.ini")
    add_custom_command(TARGET KbmPad POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
                "${CMAKE_SOURCE_DIR}/config.ini"
                "$<TARGET_FILE_DIR:KbmPad>")
endif()
