// Watch Dogs' vertex stage's own step for the types whose vertex shader takes the mesh as stored: the vertex
// unchanged. A type whose vertex shader builds its shape (DriverWire's wire from its template) defines wd_vertex in its
// own file instead; The module manifest puts this after the type's file otherwise.

fn wd_vertex(vertex: WdVertex) -> WdVertex {
    return vertex;
}
