/** @format */

import { element } from "../core/dom.js";

// Preserve the original linked parameter types and descriptions by moving nodes.
export function parameterTables ()
{
  for ( const dl of document.querySelectorAll( "article[data-uid] dl.parameters" ) )
  {
    const children = [ ...dl.children ];
    if ( !children.length || !children.every( n => n.matches( "dt,dd" ) ) || !children[ 0 ].matches( "dt" ) ) continue;
    const entries = [];
    for ( const node of children )
    {
      if ( node.matches( "dt" ) ) entries.push( { term: node, descriptions: [] } );
      else entries.at( -1 ).descriptions.push( node );
    }
    if ( !entries.every( e => e.term.querySelector( "code" ) ) ) continue;
    const table = element( "table", "gei-parameter-table" );
    const header = table.createTHead().insertRow();
    for ( const label of [ "Parameter", "Type", "Description" ] ) { const th = element( "th", "", label ); th.scope = "col"; header.append( th ); }
    const body = table.createTBody();
    for ( const entry of entries )
    {
      const row = body.insertRow(); const name = entry.term.querySelector( "code" );
      const nameCell = row.insertCell(); nameCell.append( name );
      const typeCell = row.insertCell(); typeCell.append( ...entry.term.childNodes );
      const desc = row.insertCell(); for ( const dd of entry.descriptions ) desc.append( ...dd.childNodes );
      if ( !desc.textContent.trim() && !desc.children.length ) desc.textContent = "—";
    }
    if ( dl.id ) table.id = dl.id;
    dl.replaceWith( table );
  }
}
