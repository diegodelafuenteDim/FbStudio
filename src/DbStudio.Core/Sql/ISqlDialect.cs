namespace DbStudio.Core.Sql;

/// <summary>
/// Lo que cambia de un motor a otro en el SQL que arma y lee FbStudio. Cada motor da el suyo
/// (<see cref="Engine.IDatabaseEngine.Dialect"/>) y el código común lo recibe, en vez de tener la sintaxis fija.
/// </summary>
public interface ISqlDialect
{
    /// <summary>Si un nombre necesita comillas dobles para escribirse tal cual: minúsculas, espacios, signos o una palabra reservada.</summary>
    bool NeedsQuotes(string name);

    /// <summary>El nombre para el SQL: entre comillas dobles solo cuando hacen falta.</summary>
    string Quote(string name);

    /// <summary>Cómo guarda el motor un nombre escrito sin comillas (Firebird lo pasa a mayúsculas).</summary>
    string StoredName(string unquoted);

    /// <summary>Si la palabra es reservada: no puede usarse como nombre sin comillas.</summary>
    bool IsReserved(string word);

    /// <summary>Un valor como literal SQL, según el tipo de la columna (textos, fechas, binarios…).</summary>
    string Literal(object? value, string dataTypeName);

    /// <summary>La sentencia que confirma la transacción en un script que arma FbStudio.</summary>
    string CommitStatement { get; }

    /// <summary>Cuántos valores acepta un «IN (…)»; con más, se arman varios unidos con OR.</summary>
    int MaxInListValues { get; }

    /// <summary>El largo máximo de un nombre de tabla o de columna sin comillas (letras, números y «_»).</summary>
    int MaxNameLength { get; }

    /// <summary>
    /// Un SELECT que devuelve solo las primeras <paramref name="count"/> filas: Firebird lo escribe «SELECT FIRST n …»; un
    /// motor con LIMIT lo pone al final.
    /// </summary>
    /// <param name="rest">Lo que sigue a la lista de columnas («\nFROM T WHERE …»).</param>
    string SelectFirst(int count, string selectList, string rest);

    /// <summary>
    /// Lo que va al final de un SELECT para pedir una página: las primeras <paramref name="count"/> filas (sin
    /// <paramref name="offset"/>) o las que siguen a las primeras <paramref name="offset"/>.
    /// </summary>
    string PageClause(int? offset, int count);

    /// <summary>Lo que ordena las filas de una tabla sin clave primaria (su lugar físico); null si el motor no lo tiene.</summary>
    string? RowIdColumn { get; }

    /// <summary>«El texto contiene el valor», sin distinguir mayúsculas (los filtros de la grilla).</summary>
    string Contains(string expression, string value);

    /// <summary>El marcador del parámetro número <paramref name="number"/> (desde 1) en el SQL que se manda al motor.</summary>
    string PositionalParameter(int number);

    /// <summary>
    /// Si un «?» suelto es un parámetro sin nombre en el editor (Firebird); si no, solo valen los «:nombre» (en
    /// PostgreSQL, «?» es un operador de jsonb).
    /// </summary>
    bool QuestionMarkIsParameter { get; }

    /// <summary>Las plantillas de fábrica del editor: consultas de todos los días y los esqueletos de rutinas del motor.</summary>
    IReadOnlyList<SqlTemplate> Templates { get; }

    /// <summary>
    /// Si en <paramref name="start"/> empieza un texto escrito con una forma propia del motor (Firebird: q'{…}'), la
    /// posición que le sigue; -1 si no. Quien llama ya vio que no está en medio de una palabra.
    /// </summary>
    int AlternativeStringEnd(string sql, int start);

    /// <summary>Parte un script en sentencias, con las reglas del motor (Firebird: el terminador, SET TERM y los cuerpos PSQL).</summary>
    IReadOnlyList<StatementSpan> SplitScript(string sql);

    /// <summary>Una orden del cliente de consola del motor (Firebird: isql), que no va al servidor; null si es SQL.</summary>
    IsqlCommand? ParseClientCommand(string statement, IReadOnlyList<SqlToken> tokens);

    /// <summary>
    /// La clase de una sentencia propia del motor, que el clasificador común no conoce (Firebird: UPDATE OR INSERT,
    /// EXECUTE PROCEDURE y EXECUTE BLOCK, SET GENERATOR…); null si es una de las comunes.
    /// </summary>
    StatementInfo? ClassifyOwnStatement(IReadOnlyList<SqlToken> tokens);

    /// <summary>Si la sentencia mueve una secuencia (Firebird: NEXT VALUE FOR, o GEN_ID con un paso que no es 0).</summary>
    bool ChangesSequences(IReadOnlyList<SqlToken> tokens);

    /// <summary>Un bloque de código suelto (Firebird: EXECUTE BLOCK): ahí «:x» es una variable, no un parámetro.</summary>
    bool IsAnonymousBlock(StatementInfo statement);

    /// <summary>Formatea una sentencia con código del motor (Firebird: PSQL); null si no es una o queda como está.</summary>
    string? FormatRoutine(string statement, SqlFormatOptions options);

    /// <summary>Las palabras clave que ofrece el autocompletado, en el orden en que se muestran.</summary>
    IReadOnlyList<string> CompletionKeywords { get; }

    /// <summary>Si la palabra está en <see cref="CompletionKeywords"/> (sin distinguir mayúsculas).</summary>
    bool IsCompletionKeyword(string word);

    /// <summary>Si es una palabra clave o una función del motor: el formateador la pasa a mayúsculas.</summary>
    bool IsKeyword(string word);

    /// <summary>Si lo escrito antes del cursor pide el nombre de una secuencia (Firebird: «GEN_ID(», «NEXT VALUE FOR»…).</summary>
    bool ExpectsSequenceName(string textBefore);

    /// <summary>
    /// La llamada a un procedimiento: para leer lo que devuelve, si es seleccionable (Firebird: «SELECT *\nFROM P(…)»), o
    /// para ejecutarlo (Firebird: «EXECUTE PROCEDURE P(…)»).
    /// </summary>
    string ProcedureCall(string call, bool selectable);

    /// <summary>Un SELECT suelto que llama a una función (Firebird: «SELECT F(…)» de la tabla de sistema de una fila).</summary>
    string FunctionCall(string call);

    /// <summary>Insertar o actualizar por la clave (Firebird: «UPDATE OR INSERT INTO T (…)\nVALUES (…)\nMATCHING (…)»).</summary>
    string Upsert(string table, string columns, string values, string key);

    /// <summary>Cómo se llaman en el menú del árbol las sentencias de arriba (Firebird: «SELECT FIRST 100 *», «UPDATE OR INSERT»…).</summary>
    TreeSqlLabels TreeSqlLabels { get; }

    /// <summary>Dónde está el error, si el mensaje del motor lo dice (renglón y columna en la sentencia enviada); null si no.</summary>
    SqlErrorPosition? ErrorPosition(string? message);

    /// <summary>Las tablas que el plan recorre enteras (sin índice), sin las del sistema.</summary>
    IReadOnlyList<string> FullScans(string? plan);

    /// <summary>La transacción que tiene tomado el registro, en un error de bloqueo; null si el error no lo dice.</summary>
    long? LockingTransaction(string? error);

    /// <summary>
    /// Si los objetos viven en schemas (PostgreSQL): «a.b» puede ser «schema.objeto», y un nombre se escribe con su schema
    /// adelante. En Firebird no: «a.b» es «tabla.columna», «alias.columna» o «paquete.rutina».
    /// </summary>
    bool HasSchemas { get; }

    /// <summary>
    /// El tipo de una columna como lo entiende la pestaña Datos (los nombres de la base común: INTEGER, VARCHAR(80), DATE,
    /// TIMESTAMP…), a partir del que informa el motor (<see cref="Metadata.DbColumn.Type"/>); null si la grilla no lo sabe
    /// escribir ni comparar (en PostgreSQL: arrays, json, intervalos, rangos, enums… decisión P-4). Esas columnas se
    /// leen, se filtran y se agrupan como texto, y no se editan (<see cref="Metadata.DbColumn.TextOnly"/>).
    /// </summary>
    string? DataTabType(string declaredType);

    /// <summary>Una expresión pasada a texto, para filtrar o agrupar las columnas que la grilla trata como texto.</summary>
    string AsText(string expression);
}
