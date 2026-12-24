<?xml version="1.0" encoding="UTF-8"?>
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:frmwrk="Corel Framework Data" exclude-result-prefixes="frmwrk">
  <xsl:output method="xml" encoding="UTF-8"/>
  <frmwrk:uiconfig>
    <frmwrk:applicationInfo userConfiguration="true"/>
  </frmwrk:uiconfig>
  <xsl:template match="@*|node()">
    <xsl:copy><xsl:apply-templates select="@*|node()"/></xsl:copy>
  </xsl:template>
  <xsl:template match="uiConfig/items">
    <xsl:copy>
      <xsl:apply-templates select="@*|node()"/>
      <xsl:if test="not(itemData[@guid='6244d835-733a-45d7-8fa9-eeb96eaa8f15'])">
        <itemData guid="6244d835-733a-45d7-8fa9-eeb96eaa8f15"
                  dynamicCommand="OpenBotStickerLayout.StickerCommand.RunLayout"
                  dynamicCategory="2cc24a3e-fe24-4708-9a74-9c75406eebcd"
                  userCaption="Разложить наклейки" userToolTip="Разложить наклейки"
                  bmpCol="0" bmpRow="0"/>
      </xsl:if>
    </xsl:copy>
  </xsl:template>
</xsl:stylesheet>
