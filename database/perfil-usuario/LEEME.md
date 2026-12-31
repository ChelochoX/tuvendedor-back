# Perfil de usuario: base de datos

La pantalla "Mi perfil" usa columnas que ya existen en `dbo.Usuarios` y
`dbo.Vendedores`. No hay tablas ni columnas nuevas.

1. Hacer una copia de seguridad.
2. Correr `01_verificar.sql`. Solo lee. Si algo dice `FALTA` o `TIPO DISTINTO`, frenar.
3. Si alguna fila dice "Se agranda en el paso 2", correr `02_aplicar.sql`. Si todo dice `OK`, no hace falta.
4. Publicar primero el back y después el front.

`03_volver_atras.sql` deja las columnas con el largo anterior. Si ya hay textos
que no entrarían, se frena sin cambiar nada.
