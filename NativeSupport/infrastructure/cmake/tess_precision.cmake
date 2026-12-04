# The CPU polygon union uses doubles. Keep tessellation at that precision until
# the final native vertex conversion, including close/touching contour edges.
file(READ "${TESS_SOURCE}/Include/tesselator.h" header)
string(REPLACE "typedef float TESSreal;" "typedef double TESSreal;" header "${header}")
if(NOT header MATCHES "typedef double TESSreal;")
    message(FATAL_ERROR "Unexpected pinned libtess2 scalar declaration")
endif()
file(WRITE "${TESS_SOURCE}/Include/tesselator.h" "${header}")
