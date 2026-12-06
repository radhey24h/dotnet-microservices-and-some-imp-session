/**
 * Deep link into Kibana Discover filtered on one correlation id.
 * The data view "applogs" (applogs-*) is created by the docker-compose `kibana-setup` job / the Terraform kibana module.
 */
export function kibanaTraceUrl(kibanaBaseUrl: string, correlationId: string): string {
  const base = kibanaBaseUrl.replace(/\/$/, "");
  const query = `CorrelationId : "${correlationId}"`;
  const state =
    `(dataSource:(dataViewId:applogs,type:dataView),` +
    `filters:!(),query:(language:kuery,query:'${encodeURIComponent(query)}'),sort:!(!('@timestamp',asc)))`;
  return `${base}/app/discover#/?_g=(time:(from:now-24h,to:now))&_a=${state}`;
}
